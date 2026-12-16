using System;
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

    private IUserTransaction? _transaction;
    private bool _disposed;
    private bool _discarded;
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
        _transaction = ownership.InitialTransaction(discard);
    }

    public TenantIdentifier? TenantIdentifier { get; }

    public SessionState State =>
        _disposed ? SessionState.Closed
        : _discarded ? SessionState.Faulted
        : SessionState.Open;

    SessionConnection IWriteTarget.Connection => _connection;

    IParameterBinder IWriteTarget.Binder => _binder;

    ImplicitTransaction IWriteTarget.ImplicitTransaction => _implicitTransaction;

    AutocommitOutcome IWriteTarget.Autocommit => _autocommit;

    // What a failure of the call is settled by: from here on the statement may have reached the server.
    // Cleared at the start of every call, so the send of an earlier one never counts for a later one.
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

    public ISessionTransaction BeginTransaction()
    {
        ThrowIfUnusable();
        _connection.Guard.ThrowIfReading();
        _transaction?.RefuseBegin();

        var transaction = new SessionTransaction(this, _connection, _connection.BeginTransaction());

        _transaction = transaction;

        return transaction;
    }

    public async ValueTask<ISessionTransaction> BeginTransactionAsync(
        CancellationToken cancellationToken = default
    )
    {
        ThrowIfUnusable();
        _connection.Guard.ThrowIfReading();
        _transaction?.RefuseBegin();
        cancellationToken.ThrowIfCancellationRequested();

        var driverTransaction = await _connection
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        var transaction = new SessionTransaction(this, _connection, driverTransaction);

        _transaction = transaction;

        return transaction;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        // Refused while a statement executes (ADR-0006, Decision 11), as for ISession.
        _connection.Guard.ThrowIfReading();
        _disposed = true;

        try
        {
            _transaction?.Dispose();
        }
        finally
        {
            _connection.Dispose();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _connection.Guard.ThrowIfReading();
        _disposed = true;

        try
        {
            if (_transaction is { } transaction)
            {
                await transaction.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            await _connection.DisposeAsync().ConfigureAwait(false);
        }
    }

    // Nothing is pending, so a commit has nothing to flush.
    void ITransactionOwner.FlushBeforeCommit() { }

    ValueTask ITransactionOwner.FlushBeforeCommitAsync(CancellationToken cancellationToken) =>
        ValueTask.CompletedTask;

    void ITransactionOwner.TransactionEnded(
        SessionTransaction transaction,
        TransactionOutcome outcome
    )
    {
        _connection.Detach(transaction.Transaction);

        if (ReferenceEquals(_transaction, transaction))
        {
            _transaction = null;
        }

        // No snapshot describes a write the database no longer holds, so an explicit rollback leaves
        // the session usable; only a commit or rollback of unknown outcome discards it.
        if (outcome == TransactionOutcome.Unknown)
        {
            Discard();
        }
    }

    private void Write<TEntity>(WriteKind kind, TEntity entity)
        where TEntity : class
    {
        var source = SourceOf(entity);
        var first = source.Begin(kind, entity);

        _connection.Guard.Enter();

        var applied = false;

        try
        {
            var writes = new StatelessWriteCursor(source);

            _writeExecutions
                .For<StatelessWriteCursor>(ProfileOf(source))
                .Execute(this, ref writes, first);
            applied = true;
            source.Accept();
        }
        catch
        {
            Fail(applied);

            throw;
        }
        finally
        {
            _connection.Guard.Exit();
            source.Release();
        }
    }

    private ValueTask WriteAsync<TEntity>(
        WriteKind kind,
        TEntity entity,
        CancellationToken cancellationToken
    )
        where TEntity : class
    {
        var source = SourceOf(entity);

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled(cancellationToken);
        }

        return SendAsync(source, source.Begin(kind, entity), cancellationToken);
    }

    private async ValueTask SendAsync(
        StatelessWrites source,
        PendingWrite first,
        CancellationToken cancellationToken
    )
    {
        _connection.Guard.Enter();

        var applied = false;

        try
        {
            var writes = new StatelessWriteCursor(source);

            await _writeExecutions
                .For<StatelessWriteCursor>(ProfileOf(source))
                .ExecuteAsync(this, writes, first, cancellationToken)
                .ConfigureAwait(false);

            applied = true;
            source.Accept();
        }
        catch
        {
            Fail(applied);

            throw;
        }
        finally
        {
            _connection.Guard.Exit();
            source.Release();
        }
    }

    /// <summary>
    /// What every write checks before it admits its entity: the session is usable, the entity is
    /// given and mapped, and no statement of the session is executing. Usage errors, which change
    /// nothing.
    /// </summary>
    private StatelessWrites<TEntity> SourceOf<TEntity>(TEntity entity)
        where TEntity : class
    {
        ThrowIfUnusable();
        ArgumentNullException.ThrowIfNull(entity);

        _sent = false;

        var source = _writes.For<TEntity>();

        _connection.Guard.ThrowIfReading();

        return source;
    }

    private FlushProfile ProfileOf(StatelessWrites source) =>
        new(
            Several: source.Count > 1,
            InTransaction: _transaction is not null,
            HasCheckedWrite: false,
            ReadsVersions: source.ReturnsVersion(source.Kind)
        );

    /// <summary>
    /// Settles a failed write (ADR-0033, Decision 3). Inside the user's transaction a failure after
    /// the executions reported the send (<see cref="IWriteTarget.BeforeSend"/>) makes the transaction
    /// rollback-only, or discards a supplied session, because the statement may have been sent; a
    /// failure before it (binding, a converter) sent nothing and leaves the transaction committable.
    /// Outside one, the execution already settled a failed statement; only a write that applied and
    /// then could not be accepted leaves an outcome the session cannot use.
    /// </summary>
    private void Fail(bool applied)
    {
        if (_transaction is { } transaction)
        {
            if (_sent)
            {
                transaction.FailedInside();
            }

            return;
        }

        if (applied)
        {
            _autocommit.DiscardApplied();
        }
    }

    private void Discard() => _discarded = true;

    private void ThrowIfUnusable()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_discarded)
        {
            throw MustBeDiscarded();
        }
    }

    private static InvalidOperationException MustBeDiscarded() =>
        new(
            "The stateless session must be discarded: a write's outcome is unknown, or its transaction ended with an unknown outcome. Dispose it and open a new one."
        );
}
