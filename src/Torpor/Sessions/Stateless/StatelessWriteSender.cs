using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Connections;
using Torpor.Sessions.Transactions;
using Torpor.Sessions.Writes;
using Torpor.Sql.Binding;
using Torpor.Sql.Providers;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// Sends the writes of a stateless session (ADR-0033, Decisions 3 and 4): it holds the statement
/// guard of a call, runs the write executions the flush uses, ends the implicit transaction a call
/// outside any transaction began, accepts what the database stored, and settles a failure. The
/// session keeps the facade and the lifecycle; the sender is the <see cref="IWriteTarget"/> of the
/// executions. It costs one object per session, which holds the references the session no longer
/// holds, and nothing per call. Not thread-safe, like its session.
/// </summary>
internal sealed class StatelessWriteSender : IWriteTarget
{
    private readonly WriteExecutionFactory _writeExecutions;
    private readonly IParameterBinder _binder;
    private readonly DbDataSource _dataSource;
    private readonly SessionConnection _connection;
    private readonly ImplicitTransaction _implicitTransaction;
    private readonly AutocommitOutcome _autocommit;
    private readonly IUserTransactionSource _transactions;
    private readonly bool _batchesEnabled;

    private bool _sent;

    /// <summary>Initializes the sender of a session.</summary>
    /// <param name="provider">The provider whose binder and failure classifier the writes use.</param>
    /// <param name="writeExecutions">The executions the provider's batching picks from.</param>
    /// <param name="connection">The session's connection.</param>
    /// <param name="discard">Discards the session, when a commit or a rollback leaves an unknown outcome.</param>
    /// <param name="transactions">
    /// The session, which gives the user's transaction as it stands: the sender reads it to choose how
    /// a call runs, and reports a failure inside it through the transaction it gives.
    /// </param>
    public StatelessWriteSender(
        DatabaseProvider provider,
        WriteExecutionFactory writeExecutions,
        SessionConnection connection,
        Action discard,
        IUserTransactionSource transactions
    )
    {
        _writeExecutions = writeExecutions;
        _binder = provider.Binder;
        _dataSource = provider.DataSource;
        _connection = connection;
        _implicitTransaction = new ImplicitTransaction(connection, discard);
        _autocommit = new AutocommitOutcome(connection, provider.FailureClassifier, discard);
        _transactions = transactions;
        _batchesEnabled = writeExecutions.BatchesEnabled;
    }

    SessionConnection IWriteTarget.Connection => _connection;

    IParameterBinder IWriteTarget.Binder => _binder;

    ImplicitTransaction IWriteTarget.ImplicitTransaction => _implicitTransaction;

    AutocommitOutcome IWriteTarget.Autocommit => _autocommit;

    // What a failure of the call is settled by: from here on the statement may have reached the server.
    // Cleared once a call holds the guard, so the send of an earlier call never counts for a later one, and a call the guard refuses never erases the send of the one running.
    void IWriteTarget.BeforeSend() => _sent = true;

    /// <summary>
    /// Admits an entity for a single write with the statement guard held, which the call keeps until
    /// <see cref="Send"/> or <see cref="SendAsync"/> ends it. A refusal gives the guard back.
    /// </summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="source">The write source of the entity type.</param>
    /// <param name="kind">An insert, an update or a delete.</param>
    /// <param name="entity">The entity.</param>
    /// <returns>The first, and only, write of the call.</returns>
    public PendingWrite Admit<TEntity>(
        IStatelessAdmission<TEntity> source,
        WriteKind kind,
        TEntity entity
    )
        where TEntity : class
    {
        _connection.Guard.Enter();

        try
        {
            return source.Begin(kind, entity);
        }
        catch
        {
            _connection.Guard.Exit();

            throw;
        }
    }

    /// <summary>
    /// Admits the entities of a multiple call with the statement guard held, which a non-empty call
    /// keeps until it ends: the sequence's own enumerator is user code, and a call it makes into the
    /// session is refused, so it cannot start another call on the source being filled. An empty
    /// sequence or a refusal gives the guard back.
    /// </summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="source">The write source of the entity type.</param>
    /// <param name="kind">An insert, an update or a delete.</param>
    /// <param name="entities">The entities.</param>
    /// <param name="first">The first write of the call when non-empty.</param>
    /// <returns><see langword="true"/> if at least one entity was admitted; <see langword="false"/> if the sequence was empty.</returns>
    public bool TryAdmit<TEntity>(
        IStatelessAdmission<TEntity> source,
        WriteKind kind,
        IEnumerable<TEntity> entities,
        out PendingWrite first
    )
        where TEntity : class
    {
        _connection.Guard.Enter();

        try
        {
            if (source.TryBeginMany(kind, entities, out first))
            {
                return true;
            }

            _connection.Guard.Exit();

            return false;
        }
        catch
        {
            _connection.Guard.Exit();

            throw;
        }
    }

    /// <summary>
    /// Sends the writes of the call whose first write was admitted, with the guard entered, and ends
    /// the call (ADR-0033, Decision 3). The implicit transaction a call outside any transaction began
    /// is the sender's to end: it commits before the call counts as applied and before the writes are
    /// accepted, and rolls back when the call fails.
    /// </summary>
    /// <param name="source">The source holding the call.</param>
    /// <param name="first">The first write of the call.</param>
    public void Send(StatelessWrites source, PendingWrite first)
    {
        // After the guard: a call it refuses must not erase what the running call already sent.
        _sent = false;

        var applied = false;

        try
        {
            var strategy = StrategyOf(source);

            if (strategy.ByType is { } byType)
            {
                TypeBucketedUpdateExecution.Execute(
                    this,
                    _writeExecutions,
                    _dataSource,
                    byType.Binder,
                    byType.Source
                );
            }
            else if (
                strategy.AsColumnArrays is not { } asArrays
                || !ColumnArrayUpdateExecution.TryExecute(
                    this,
                    _dataSource,
                    asArrays.Binder,
                    asArrays.Source
                )
            )
            {
                var writes = new StatelessWriteCursor(source);

                _writeExecutions
                    .For<StatelessWriteCursor>(ProfileOf(source))
                    .Execute(this, ref writes, first);
            }

            _implicitTransaction.Commit();

            applied = true;
            Accept(source);
        }
        catch
        {
            var begun = _implicitTransaction.IsActive;

            _implicitTransaction.TryRollback();
            Fail(source, applied, begun);

            throw;
        }
        finally
        {
            _connection.Guard.Exit();
            source.Release();
        }
    }

    /// <summary>Sends the writes of the call asynchronously; see <see cref="Send"/>.</summary>
    /// <param name="source">The source holding the call.</param>
    /// <param name="first">The first write of the call.</param>
    /// <param name="cancellationToken">Cancels the statements.</param>
    /// <returns>A task that completes when the call is sent and accepted.</returns>
    public async ValueTask SendAsync(
        StatelessWrites source,
        PendingWrite first,
        CancellationToken cancellationToken
    )
    {
        // After the guard: a call it refuses must not erase what the running call already sent.
        _sent = false;

        var applied = false;

        try
        {
            var strategy = StrategyOf(source);

            if (strategy.ByType is { } byType)
            {
                await TypeBucketedUpdateExecution
                    .ExecuteAsync(
                        this,
                        _writeExecutions,
                        _dataSource,
                        byType.Binder,
                        byType.Source,
                        cancellationToken
                    )
                    .ConfigureAwait(false);
            }
            else if (
                strategy.AsColumnArrays is not { } asArrays
                || !await ColumnArrayUpdateExecution
                    .TryExecuteAsync(
                        this,
                        _dataSource,
                        asArrays.Binder,
                        asArrays.Source,
                        cancellationToken
                    )
                    .ConfigureAwait(false)
            )
            {
                var writes = new StatelessWriteCursor(source);

                await _writeExecutions
                    .For<StatelessWriteCursor>(ProfileOf(source))
                    .ExecuteAsync(this, writes, first, cancellationToken)
                    .ConfigureAwait(false);
            }

            await _implicitTransaction.CommitAsync(cancellationToken).ConfigureAwait(false);

            applied = true;
            Accept(source);
        }
        catch
        {
            var begun = _implicitTransaction.IsActive;

            await _implicitTransaction.TryRollbackAsync().ConfigureAwait(false);
            Fail(source, applied, begun);

            throw;
        }
        finally
        {
            _connection.Guard.Exit();
            source.Release();
        }
    }

    /// <summary>
    /// Accepts what the statements stored, the one place that does (ADR-0033, Decision 4). A failure
    /// here follows the stateful session's rule: the cause is wrapped in an exception that says
    /// whether the write is committed or inside the active transaction, and <see cref="Fail"/> settles
    /// the session as for any write that applied and could not be used.
    /// </summary>
    private void Accept(StatelessWrites source)
    {
        try
        {
            source.Accept();
        }
        catch (Exception failure) when (failure is not OutOfMemoryException)
        {
            throw AcceptanceFailure.ForStatelessSession(failure, _transactions.Current is not null);
        }
    }

    // Only an update can go as column arrays, when batching is on and the driver can bind them. A
    // call of several concrete types cannot be one column-array statement, so it is updated one
    // bucket per type (ADR-0034, §3.4). Whatever is left is written element by element.
    private SendStrategy StrategyOf(StatelessWrites source)
    {
        if (
            !_batchesEnabled
            || source.Kind != WriteKind.Update
            || _binder is not IColumnArrayBinder arrayBinder
        )
        {
            return SendStrategy.ElementByElement;
        }

        if (source is ITypeBucketedSource buckets && buckets.CanUpdateByType(_dataSource))
        {
            return SendStrategy.BucketedByType(arrayBinder, buckets);
        }

        if (
            source.Count >= 2
            && source is IColumnArrayUpdateSource columns
            && columns.CanExecuteColumnArrayUpdate(_dataSource)
        )
        {
            return SendStrategy.OneColumnArrayStatement(arrayBinder, columns);
        }

        return SendStrategy.ElementByElement;
    }

    private FlushProfile ProfileOf(StatelessWrites source) =>
        new(
            Several: source.Count > 1,
            InTransaction: _transactions.Current is not null,
            HasCheckedWrite: source.Kind.ChecksRows(),
            ReadsVersions: source.ReturnsVersion(source.Kind)
        );

    /// <summary>
    /// Settles a failed write (ADR-0033, Decision 3). Inside the user's transaction a failure after
    /// the executions reported the send (<see cref="IWriteTarget.BeforeSend"/>) makes the transaction
    /// rollback-only, or discards a supplied session, because the statement may have been sent; a
    /// failure before it (binding, a converter) sent nothing and leaves the transaction committable.
    /// Outside one, the execution already settled a failed statement; only a write that applied and
    /// then could not be accepted leaves an outcome the session cannot use, and so does one whose
    /// outcome is unknown (no row count) that no transaction of the call's own covered: a rollback
    /// that succeeded leaves nothing applied, and one that failed already discarded the session.
    /// </summary>
    /// <param name="source">The source of the failed call.</param>
    /// <param name="applied">Whether the statements applied: committed, or sent with no transaction to undo them.</param>
    /// <param name="begun">Whether the call had begun a transaction of its own when it failed, which its rollback ended.</param>
    private void Fail(StatelessWrites source, bool applied, bool begun)
    {
        if (_transactions.Current is { } transaction)
        {
            if (_sent)
            {
                transaction.FailedInside();
            }

            return;
        }

        if (applied || (source.OutcomeUnknown && !begun))
        {
            _autocommit.DiscardApplied();
        }
    }

    // How one call is sent: by type buckets, as one column-array statement, or element by element,
    // when it is neither. Each way that binds arrays carries the binder it needs.
    private readonly struct SendStrategy
    {
        private SendStrategy(
            (IColumnArrayBinder Binder, ITypeBucketedSource Source)? byType,
            (IColumnArrayBinder Binder, IColumnArrayUpdateSource Source)? asColumnArrays
        )
        {
            ByType = byType;
            AsColumnArrays = asColumnArrays;
        }

        public static SendStrategy ElementByElement => default;

        public (IColumnArrayBinder Binder, ITypeBucketedSource Source)? ByType { get; }

        public (IColumnArrayBinder Binder, IColumnArrayUpdateSource Source)? AsColumnArrays { get; }

        public static SendStrategy BucketedByType(
            IColumnArrayBinder binder,
            ITypeBucketedSource source
        ) => new((binder, source), null);

        public static SendStrategy OneColumnArrayStatement(
            IColumnArrayBinder binder,
            IColumnArrayUpdateSource source
        ) => new(null, (binder, source));
    }
}
