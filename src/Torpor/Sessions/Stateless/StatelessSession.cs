using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Diagnostics;
using Torpor.Sessions.Connections;
using Torpor.Sessions.Flushing;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Sessions.Transactions;
using Torpor.Sessions.Writes;
using Torpor.Sql.Binding;
using Torpor.Sql.Providers;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// The stateless session (ADR-0033): every write runs its statement before the call returns, through
/// the write executions the flush uses, with no identity map, no snapshot and no tracker. It holds
/// one write source per entity type it wrote, and nothing that grows with the rows. Not thread-safe;
/// see <see cref="IStatelessSession"/>.
/// </summary>
internal sealed class StatelessSession
    : IStatelessSession,
        ITransactionOwner,
        IUserTransactionSource,
        IQueryOrigin,
        IEntityRowsSource,
        IRowReaderSource
{
    private readonly IParameterBinder _binder;
    private readonly CompiledCatalog _catalog;
    private readonly ISqlDialect _dialect;
    private readonly SessionConnection _connection;
    private readonly StatelessWriteSender _sender;
    private readonly StatelessWriteSources _writes;

    private StatelessReaders? _readers;
    private StatelessReferenceTargets? _targets;
    private StatelessCollectionSource? _collections;
    private StatelessElementCollectionSource? _elementCollections;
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

        _binder = provider.Binder;
        _catalog = catalog;
        _dialect = provider.Dialect;
        _connection = ownership.Connect(provider, observer);
        _sender = new StatelessWriteSender(provider, writeExecutions, _connection, discard, this);
        _writes = new StatelessWriteSources(catalog, tenant);
        _lifecycle = new SessionLifecycle(ownership.InitialTransaction(discard));
    }

    public TenantIdentifier? TenantIdentifier { get; }

    public SessionState State => _lifecycle.State;

    // SessionLifecycle must stay a mutable value field on the session rather than implementing an
    // interface itself (boxing would copy it), so the session forwards Transactions.Current here.
    IUserTransaction? IUserTransactionSource.Current => _lifecycle.Current;

    SessionConnection IQueryOrigin.Connection => _connection;

    IUserTransactionSource IQueryOrigin.Transactions => this;

    bool IQueryOrigin.StagesEntities => false;

    private StatelessReaders Readers =>
        _readers ??= new StatelessReaders(_catalog, TenantIdentifier);

    private StatelessReferenceTargets Targets =>
        _targets ??= new StatelessReferenceTargets(this, Readers, _binder);

    private StatelessCollectionSource Collections =>
        _collections ??= new StatelessCollectionSource(_connection, this, Readers, _binder);

    private StatelessElementCollectionSource ElementCollections =>
        _elementCollections ??= new StatelessElementCollectionSource(_connection, this, _binder);

    private StatelessRowReader ReadsById
    {
        get
        {
            ThrowIfUnusable();

            return new(this, Readers, _binder);
        }
    }

    void IQueryOrigin.ThrowIfUnusable() => ThrowIfUnusable();

    QueryExecution IQueryOrigin.ExecutionFor(StatementKind kind) => ExecuteOnly.Instance;

    ISQLQuery<TEntity> IEntityRowsSource.EntityQueryOf<TEntity>(
        DbCommand command,
        EntityRefresh refresh,
        bool? readOnly
    )
    {
        var reader = Readers.For<TEntity>();

        return new SqlEntityQuery<TEntity, UntrackedRows<TEntity>>(
            this,
            command,
            new(reader, _catalog.ColumnMapsOf<TEntity>(), command.CommandText),
            readOnly
        );
    }

    RowReader<TResult> IRowReaderSource.RowReaderOf<TResult>(
        ResultTransformer<TResult> transformer,
        string commandText
    ) => transformer.CreateReader(_catalog, commandText);

    /// <summary>
    /// Gets the write source of an entity type, creating it; for tests only, the one test-only seam
    /// of the session and its write sources (see <see cref="StatelessWrites.IsIdle"/>).
    /// </summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <returns>The source.</returns>
    internal StatelessWrites<TEntity> WritesOf<TEntity>()
        where TEntity : class => _writes.For<TEntity>();

    public TEntity? Get<TEntity, TId>(TId id)
        where TEntity : class
        where TId : notnull, IEquatable<TId> => ReadsById.Get<TEntity, TId>(id);

    public ValueTask<TEntity?> GetAsync<TEntity, TId>(
        TId id,
        CancellationToken cancellationToken = default
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId> =>
        ReadsById.GetAsync<TEntity, TId>(id, cancellationToken);

    public TEntity? Get<TEntity, TId>(TId id, LockMode lockMode)
        where TEntity : class
        where TId : notnull, IEquatable<TId> => ReadsById.Get<TEntity, TId>(id, lockMode);

    public ValueTask<TEntity?> GetAsync<TEntity, TId>(
        TId id,
        LockMode lockMode,
        CancellationToken cancellationToken = default
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId> =>
        ReadsById.GetAsync<TEntity, TId>(id, lockMode, cancellationToken);

    public void Refresh<TEntity>(TEntity entity)
        where TEntity : class => ReadsById.Refresh(entity);

    public ValueTask RefreshAsync<TEntity>(
        TEntity entity,
        CancellationToken cancellationToken = default
    )
        where TEntity : class => ReadsById.RefreshAsync(entity, cancellationToken);

    public void Refresh<TEntity>(TEntity entity, LockMode lockMode)
        where TEntity : class => ReadsById.Refresh(entity, lockMode);

    public ValueTask RefreshAsync<TEntity>(
        TEntity entity,
        LockMode lockMode,
        CancellationToken cancellationToken = default
    )
        where TEntity : class => ReadsById.RefreshAsync(entity, lockMode, cancellationToken);

    public ICriteria<TEntity> Query<TEntity>()
        where TEntity : class
    {
        ThrowIfUnusable();
        RefuseSubtypeCriteria<TEntity>();

        var reader = Readers.For<TEntity>();

        return new StatelessCriteria<TEntity>(
            new(
                this,
                reader,
                _dialect,
                _binder,
                Targets,
                Collections,
                ElementCollections,
                Readers,
                TenantIdentifier
            ),
            new(_catalog.ShapeOf<TEntity>())
        );
    }

    public ISQLQuery CreateSQLQuery(
        [InterpolatedStringHandlerArgument("")] ref SqlQueryHandler sql
    ) =>
        sql.IsPrepared
            ? sql.Complete(this)
            : throw new ArgumentException(SqlQueryHandler.NotPrepared, nameof(sql));

    public PreparedSqlQuery PrepareSQLQuery()
    {
        ThrowIfUnusable();

        return new PreparedSqlQuery(
            new SqlQuery(
                this,
                this,
                this,
                _connection.CreateCommand(),
                _binder,
                _catalog.Conversions,
                _catalog.MappedNames
            )
        );
    }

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

    public void InsertMultiple<TEntity>(IEnumerable<TEntity> entities)
        where TEntity : class => WriteMany(WriteKind.Insert, entities);

    public ValueTask InsertMultipleAsync<TEntity>(
        IEnumerable<TEntity> entities,
        CancellationToken cancellationToken = default
    )
        where TEntity : class => WriteManyAsync(WriteKind.Insert, entities, cancellationToken);

    public void UpdateMultiple<TEntity>(IEnumerable<TEntity> entities)
        where TEntity : class => WriteMany(WriteKind.Update, entities);

    public ValueTask UpdateMultipleAsync<TEntity>(
        IEnumerable<TEntity> entities,
        CancellationToken cancellationToken = default
    )
        where TEntity : class => WriteManyAsync(WriteKind.Update, entities, cancellationToken);

    public void DeleteMultiple<TEntity>(IEnumerable<TEntity> entities)
        where TEntity : class => WriteMany(WriteKind.Delete, entities);

    public ValueTask DeleteMultipleAsync<TEntity>(
        IEnumerable<TEntity> entities,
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

        var first = _sender.Admit(source, kind, entity);

        _sender.Send(source.Target, first);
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

        var first = _sender.Admit(source, kind, entity);

        return _sender.SendAsync(source.Target, first, cancellationToken);
    }

    private void WriteMany<TEntity>(WriteKind kind, IEnumerable<TEntity> entities)
        where TEntity : class
    {
        var source = SourceOf<TEntity>(entities, nameof(entities));

        if (_sender.TryAdmit(source, kind, entities, out var first))
        {
            _sender.Send(source.Target, first);
        }
    }

    private ValueTask WriteManyAsync<TEntity>(
        WriteKind kind,
        IEnumerable<TEntity> entities,
        CancellationToken cancellationToken
    )
        where TEntity : class
    {
        var source = SourceOf<TEntity>(entities, nameof(entities));

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled(cancellationToken);
        }

        return _sender.TryAdmit(source, kind, entities, out var first)
            ? _sender.SendAsync(source.Target, first, cancellationToken)
            : ValueTask.CompletedTask;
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

    // A subtype's criteria need the discriminator predicate (ADR-0034, Slice 4); without it a query
    // would read the rows of sibling types.
    private void RefuseSubtypeCriteria<TEntity>()
        where TEntity : class
    {
        if (_catalog.TryGetSubclass(EntitySlot<TEntity>.Index, out var subclass))
        {
            throw new NotSupportedException(
                $"Criteria queries over the subclass '{subclass.EntityName}' are not supported yet: query '{subclass.RootModel.EntityName}' or use CreateSQLQuery with AddEntity<{typeof(TEntity).Name}>()."
            );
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
            "The stateless session must be discarded: a write's outcome is unknown, a committed write could not be accepted, a database call failed inside its supplied transaction, or its transaction ended with an unknown outcome. Dispose it and open a new one."
        );
}
