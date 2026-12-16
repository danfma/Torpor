using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Diagnostics;
using Torpor.Sessions.Connections;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Transactions;
using Torpor.Sessions.Writes;
using Torpor.Sql.Binding;
using Torpor.Sql.Providers;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// The stateless session (ADR-0033): every write runs its statement before the call returns, through
/// the write executions the flush uses, with no identity map, no snapshot and no tracker. It holds
/// one write source per entity type it wrote, and nothing that grows with the rows. Not thread-safe;
/// see <see cref="IStatelessSession"/>.
/// </summary>
internal sealed class StatelessSession : IStatelessSession, ITransactionOwner, IWriteTarget
{
    private readonly WriteExecutionFactory _writeExecutions;
    private readonly IParameterBinder _binder;
    private readonly SessionConnection _connection;
    private readonly ImplicitTransaction _implicitTransaction;
    private readonly AutocommitOutcome _autocommit;
    private readonly StatelessWriteSources _writes;

    private SessionLifecycle _lifecycle;
    private bool _sent;

    public StatelessSession(
        DatabaseProvider provider,
        CompiledCatalog catalog,
        WriteExecutionFactory writeExecutions,
        SessionOwnership ownership,
        StatementObserver observer,
        TenantIdentifier? tenant = null
    )
    {
        var discard = Discard;
        TenantIdentifier = tenant;

        _writeExecutions = writeExecutions;
        _binder = provider.Binder;
        _connection = ownership.Connect(provider, observer);
        _implicitTransaction = new ImplicitTransaction(_connection, discard);
        _autocommit = new AutocommitOutcome(_connection, provider.FailureClassifier, discard);
        _writes = new StatelessWriteSources(catalog, tenant);
        _lifecycle = new SessionLifecycle(ownership.InitialTransaction(discard));
    }

    public TenantIdentifier? TenantIdentifier { get; }

    public SessionState State => _lifecycle.State;

    SessionConnection IWriteTarget.Connection => _connection;

    IParameterBinder IWriteTarget.Binder => _binder;

    ImplicitTransaction IWriteTarget.ImplicitTransaction => _implicitTransaction;

    AutocommitOutcome IWriteTarget.Autocommit => _autocommit;

    // What a failure of the call is settled by: from here on the statement may have reached the server.
    // Cleared once a call holds the guard, so the send of an earlier call never counts for a later one, and a call the guard refuses never erases the send of the one running.
    void IWriteTarget.BeforeSend() => _sent = true;

    /// <summary>
    /// Gets the write source of an entity type, creating it; for tests only, the one test-only seam
    /// of the session and its write sources (see <see cref="StatelessWrites.IsIdle"/>).
    /// </summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <returns>The source.</returns>
    internal StatelessWrites<TEntity> WritesOf<TEntity>()
        where TEntity : class => _writes.For<TEntity>();

    public void Insert<TEntity>(TEntity entity)
        where TEntity : class => Write(WriteKind.Insert, entity);

    public ValueTask InsertAsync<TEntity>(
        TEntity entity,
        CancellationToken cancellationToken = default
    )
        where TEntity : class => WriteAsync(WriteKind.Insert, entity, cancellationToken);

    public void Update<TEntity>(TEntity entity)
        where TEntity : class => Write(WriteKind.Update, entity);

    public ValueTask UpdateAsync<TEntity>(
        TEntity entity,
        CancellationToken cancellationToken = default
    )
        where TEntity : class => WriteAsync(WriteKind.Update, entity, cancellationToken);

    public void Delete<TEntity>(TEntity entity)
        where TEntity : class => Write(WriteKind.Delete, entity);

    public ValueTask DeleteAsync<TEntity>(
        TEntity entity,
        CancellationToken cancellationToken = default
    )
        where TEntity : class => WriteAsync(WriteKind.Delete, entity, cancellationToken);

    public void InsertMultiple<TEntity>(IReadOnlyCollection<TEntity> entities)
        where TEntity : class => WriteMany(WriteKind.Insert, entities);

    public ValueTask InsertMultipleAsync<TEntity>(
        IReadOnlyCollection<TEntity> entities,
        CancellationToken cancellationToken = default
    )
        where TEntity : class => WriteManyAsync(WriteKind.Insert, entities, cancellationToken);

    public void UpdateMultiple<TEntity>(IReadOnlyCollection<TEntity> entities)
        where TEntity : class => WriteMany(WriteKind.Update, entities);

    public ValueTask UpdateMultipleAsync<TEntity>(
        IReadOnlyCollection<TEntity> entities,
        CancellationToken cancellationToken = default
    )
        where TEntity : class => WriteManyAsync(WriteKind.Update, entities, cancellationToken);

    public void DeleteMultiple<TEntity>(IReadOnlyCollection<TEntity> entities)
        where TEntity : class => WriteMany(WriteKind.Delete, entities);

    public ValueTask DeleteMultipleAsync<TEntity>(
        IReadOnlyCollection<TEntity> entities,
        CancellationToken cancellationToken = default
    )
        where TEntity : class => WriteManyAsync(WriteKind.Delete, entities, cancellationToken);

    public ISessionTransaction BeginTransaction()
    {
        ThrowIfUnusable();

        return _lifecycle.Begin(this, _connection);
    }

    public async ValueTask<ISessionTransaction> BeginTransactionAsync(
        CancellationToken cancellationToken = default
    )
    {
        ThrowIfUnusable();
        _lifecycle.EnsureCanBegin(_connection);
        cancellationToken.ThrowIfCancellationRequested();

        var driverTransaction = await _connection
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        return _lifecycle.Begun(this, _connection, driverTransaction);
    }

    public void Dispose() => _lifecycle.Dispose(_connection);

    public async ValueTask DisposeAsync() =>
        await _lifecycle.DisposeAsync(_connection).ConfigureAwait(false);

    // Nothing is pending, so a commit has nothing to flush.
    void ITransactionOwner.FlushBeforeCommit() { }

    ValueTask ITransactionOwner.FlushBeforeCommitAsync(CancellationToken cancellationToken) =>
        ValueTask.CompletedTask;

    void ITransactionOwner.TransactionEnded(
        SessionTransaction transaction,
        TransactionOutcome outcome
    ) =>
        // No snapshot describes a write the database no longer holds, so an explicit rollback leaves
        // the session usable; only a commit or rollback of unknown outcome discards it.
        _lifecycle.Ended(
            _connection,
            transaction,
            discardsSession: outcome == TransactionOutcome.Unknown
        );

    private void Write<TEntity>(WriteKind kind, TEntity entity)
        where TEntity : class
    {
        var source = SourceOf<TEntity>(entity, nameof(entity));
        var first = source.Begin(kind, entity);

        _connection.Guard.Enter();
        Execute(source, first);
    }

    private ValueTask WriteAsync<TEntity>(
        WriteKind kind,
        TEntity entity,
        CancellationToken cancellationToken
    )
        where TEntity : class
    {
        var source = SourceOf<TEntity>(entity, nameof(entity));

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled(cancellationToken);
        }

        var first = source.Begin(kind, entity);

        _connection.Guard.Enter();

        return SendAsync(source, first, cancellationToken);
    }

    private void WriteMany<TEntity>(WriteKind kind, IReadOnlyCollection<TEntity> entities)
        where TEntity : class
    {
        var source = SourceOf<TEntity>(entities, nameof(entities));
        var count = entities.Count;

        if (count == 0)
        {
            return;
        }

        Execute(source, AdmitMany(source, kind, entities, count));
    }

    private ValueTask WriteManyAsync<TEntity>(
        WriteKind kind,
        IReadOnlyCollection<TEntity> entities,
        CancellationToken cancellationToken
    )
        where TEntity : class
    {
        var source = SourceOf<TEntity>(entities, nameof(entities));

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled(cancellationToken);
        }

        var count = entities.Count;

        if (count == 0)
        {
            return ValueTask.CompletedTask;
        }

        return SendAsync(source, AdmitMany(source, kind, entities, count), cancellationToken);
    }

    /// <summary>
    /// Admits the collection of a multiple call with the statement guard held, which the call keeps
    /// until it ends: the collection's own enumerator is user code, and a call it makes into the
    /// session is refused, so it cannot start another call on the source being filled.
    /// </summary>
    private PendingWrite AdmitMany<TEntity>(
        StatelessWrites<TEntity> source,
        WriteKind kind,
        IReadOnlyCollection<TEntity> entities,
        int count
    )
        where TEntity : class
    {
        _connection.Guard.Enter();

        try
        {
            return source.BeginMany(kind, entities, count);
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
    /// is the session's to end: it commits before the call counts as applied and before the writes are
    /// accepted, and rolls back when the call fails.
    /// </summary>
    private void Execute(StatelessWrites source, PendingWrite first)
    {
        // After the guard: a call it refuses must not erase what the running call already sent.
        _sent = false;

        var applied = false;

        try
        {
            var writes = new StatelessWriteCursor(source);

            _writeExecutions
                .For<StatelessWriteCursor>(ProfileOf(source))
                .Execute(this, ref writes, first);

            if (_implicitTransaction.IsActive)
            {
                // Still undoable: a collection that changed is seen in time to roll the call back.
                source.EnsureUnchanged();
                _implicitTransaction.Commit();
            }

            applied = true;
            Accept(source);
        }
        catch
        {
            var undone = _implicitTransaction.IsActive;

            _implicitTransaction.TryRollback();
            Fail(source, applied, undone);

            throw;
        }
        finally
        {
            _connection.Guard.Exit();
            source.Release();
        }
    }

    private async ValueTask SendAsync(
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
            var writes = new StatelessWriteCursor(source);

            await _writeExecutions
                .For<StatelessWriteCursor>(ProfileOf(source))
                .ExecuteAsync(this, writes, first, cancellationToken)
                .ConfigureAwait(false);

            if (_implicitTransaction.IsActive)
            {
                source.EnsureUnchanged();

                await _implicitTransaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }

            applied = true;
            Accept(source);
        }
        catch
        {
            var undone = _implicitTransaction.IsActive;

            await _implicitTransaction.TryRollbackAsync().ConfigureAwait(false);
            Fail(source, applied, undone);

            throw;
        }
        finally
        {
            _connection.Guard.Exit();
            source.Release();
        }
    }

    /// <summary>
    /// What every write checks before it admits its entity or collection: the session is usable, the
    /// argument is given, the type is mapped, and no statement of the session is executing. Usage errors, which change
    /// nothing.
    /// </summary>
    private StatelessWrites<TEntity> SourceOf<TEntity>(object? argument, string parameter)
        where TEntity : class
    {
        ThrowIfUnusable();
        ArgumentNullException.ThrowIfNull(argument, parameter);

        var source = _writes.For<TEntity>();

        _connection.Guard.ThrowIfReading();

        return source;
    }

    private FlushProfile ProfileOf(StatelessWrites source) =>
        new(
            Several: source.Count > 1,
            InTransaction: _lifecycle.Current is not null,
            HasCheckedWrite: source.Kind.ChecksRows(),
            ReadsVersions: source.ReturnsVersion(source.Kind)
        );

    /// <summary>
    /// Accepts what the statement stored, the one place that does (ADR-0033, Decision 4). A failure
    /// here follows the stateful session's rule: the cause is wrapped in an exception that says
    /// whether the write is committed or inside the active transaction, and
    /// <see cref="Fail"/> settles the session as for any write that applied and could not be used.
    /// </summary>
    private void Accept(StatelessWrites source)
    {
        try
        {
            source.Accept();
        }
        catch (Exception failure) when (failure is not OutOfMemoryException)
        {
            throw AcceptanceFailure.ForStatelessSession(failure, _lifecycle.Current is not null);
        }
    }

    /// <summary>
    /// Settles a failed write (ADR-0033, Decision 3). Inside the user's transaction a failure after
    /// the executions reported the send (<see cref="IWriteTarget.BeforeSend"/>) makes the transaction
    /// rollback-only, or discards a supplied session, because the statement may have been sent; a
    /// failure before it (binding, a converter) sent nothing and leaves the transaction committable.
    /// Outside one, the execution already settled a failed statement; only a write that applied and
    /// then could not be accepted leaves an outcome the session cannot use, and so does one whose
    /// outcome is unknown (no row count) that no transaction of the call's own undid: a rollback that
    /// succeeded leaves nothing applied, and one that failed already discarded the session.
    /// </summary>
    /// <param name="source">The source of the failed call.</param>
    /// <param name="applied">Whether the statements applied: committed, or sent with no transaction to undo them.</param>
    /// <param name="undone">Whether the call began a transaction of its own, which was rolled back.</param>
    private void Fail(StatelessWrites source, bool applied, bool undone)
    {
        if (_lifecycle.Current is not null)
        {
            if (_sent)
            {
                _lifecycle.FailedInside();
            }

            return;
        }

        if (applied || (source.OutcomeUnknown && !undone))
        {
            _autocommit.DiscardApplied();
        }
    }

    private void Discard() => _lifecycle.Discard();

    private void ThrowIfUnusable()
    {
        _lifecycle.ThrowIfDisposed(this);

        if (_lifecycle.IsDiscarded)
        {
            throw MustBeDiscarded();
        }
    }

    private static InvalidOperationException MustBeDiscarded() =>
        new(
            "The stateless session must be discarded: a write's outcome is unknown, a committed write could not be accepted, or its transaction ended with an unknown outcome. Dispose it and open a new one."
        );
}
