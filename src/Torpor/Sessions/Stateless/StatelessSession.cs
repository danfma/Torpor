using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Diagnostics;
using Torpor.Sessions.Connections;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Transactions;
using Torpor.Sessions.Writes;
using Torpor.Sql.Providers;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// The stateless session (ADR-0033): every write runs its statement before the call returns, through
/// the write executions the flush uses, with no identity map, no snapshot and no tracker. It holds
/// one write source per entity type it wrote, and nothing that grows with the rows. Not thread-safe;
/// see <see cref="IStatelessSession"/>.
/// </summary>
internal sealed class StatelessSession : IStatelessSession, ITransactionOwner, IWriteSettlement
{
    private readonly SessionConnection _connection;
    private readonly StatelessWriteSender _sender;
    private readonly StatelessWriteSources _writes;

    private SessionLifecycle _lifecycle;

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

        _connection = ownership.Connect(provider, observer);
        _sender = new StatelessWriteSender(provider, writeExecutions, _connection, discard, this);
        _writes = new StatelessWriteSources(catalog, tenant);
        _lifecycle = new SessionLifecycle(ownership.InitialTransaction(discard));
    }

    public TenantIdentifier? TenantIdentifier { get; }

    public SessionState State => _lifecycle.State;

    bool IWriteSettlement.InTransaction => _lifecycle.Current is not null;

    void IWriteSettlement.FailedInsideTransaction() => _lifecycle.FailedInside();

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

        _sender.Send(source, _sender.Admit(source, kind, entity));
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

        return _sender.SendAsync(source, _sender.Admit(source, kind, entity), cancellationToken);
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

        _sender.Send(source, _sender.Admit(source, kind, entities, count));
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

        return _sender.SendAsync(
            source,
            _sender.Admit(source, kind, entities, count),
            cancellationToken
        );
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
