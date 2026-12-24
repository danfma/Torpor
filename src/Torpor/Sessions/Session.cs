using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Conversion;
using Torpor.Diagnostics;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Connections;
using Torpor.Sessions.Flushing;
using Torpor.Sessions.Joins;
using Torpor.Sessions.Joins.Coalescing;
using Torpor.Sessions.Loading;
using Torpor.Sessions.Locking;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Sessions.Tracking;
using Torpor.Sessions.Transactions;
using Torpor.Sessions.Writes;
using Torpor.Sql.Binding;
using Torpor.Sql.Providers;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions;

/// <summary>
/// The session. Every operation runs a CPU-only core on the entity's tracker (find, prepare,
/// hydrate, accept) and differs between its sync and async flavours only in how the command is
/// executed. Not thread-safe; see <see cref="ISession"/>.
/// </summary>
internal sealed class Session
    : ISession,
        ITransactionOwner,
        IWriteTarget,
        IUserTransactionSource,
        IFlushTarget,
        IFlushingQueryOrigin,
        ITrackedQueryOrigin,
        IEntityRowsSource,
        IRowReaderSource,
        ILoaderSession,
        IElementCollectionSource,
        IQueuedRowRegistry
{
    private readonly WriteExecutionFactory _writeExecutions;
    private readonly IParameterBinder _binder;
    private readonly SessionConnection _connection;
    private readonly ImplicitTransaction _implicitTransaction;
    private readonly AutocommitOutcome _autocommit;
    private readonly EntityTrackers _trackers;
    private readonly CompiledCatalog _catalog;
    private readonly ISqlDialect _dialect;

    private FlushPolicy _flushPolicy = AutoFlushPolicy.Instance;
    private CollectionCascadePass? _cascade;

    // From a flush's cascade pass to the end of its writes, through IsDirty's inspection and through
    // the accept of a flush: the walks that hold entry indices, which Evict, Clear and Contains must
    // not run inside (ADR-0031). A depth, because an IsDirty or an automatic flush can nest.
    private int _walkingEntries;
    private CollectionChildrenReader? _children;
    private ElementCollectionReader? _elementChildren;
    private ReferenceTargetsReader? _targets;
    private QueuedRowRegistry? _queuedRows;
    private SessionLifecycle _lifecycle;
    private bool _defaultReadOnly;

    public Session(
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
        _catalog = catalog;
        _dialect = provider.Dialect;
        _connection = ownership.Connect(provider, observer);
        _implicitTransaction = new ImplicitTransaction(_connection, discard);
        _autocommit = new AutocommitOutcome(_connection, provider.FailureClassifier, discard);
        _trackers = new EntityTrackers(catalog, this);
        _lifecycle = new SessionLifecycle(ownership.InitialTransaction(discard));
    }

    public TenantIdentifier? TenantIdentifier { get; }

    public SessionState State => _lifecycle.State;

    bool ICollectionSource.IsDisposed => _lifecycle.IsDisposed;

    bool IElementCollectionSource.IsDisposed => _lifecycle.IsDisposed;

    SessionConnection IWriteTarget.Connection => _connection;

    IParameterBinder IWriteTarget.Binder => _binder;

    ImplicitTransaction IWriteTarget.ImplicitTransaction => _implicitTransaction;

    AutocommitOutcome IWriteTarget.Autocommit => _autocommit;

    IUserTransaction? IUserTransactionSource.Current => _lifecycle.Current;

    SessionConnection IQueryOrigin.Connection => _connection;

    IUserTransactionSource IQueryOrigin.Transactions => this;

    bool IQueryOrigin.StagesEntities => !InUserTransaction;

    ValueConversions IQueryOrigin.Conversions => _catalog.Conversions;

    IFlushTarget IFlushingQueryOrigin.Flushing => this;

    ReadMode IReadModeSource.ImplicitReadMode => ReadMode.Implicit(_defaultReadOnly);

    ReadMode IReadModeSource.ExplicitReadMode(bool? readOnly) =>
        ReadMode.Explicit(readOnly ?? _defaultReadOnly);

    /// <summary>Gets the mode of an explicit read that does not say otherwise: <c>Get</c> and the queries the application runs (ADR-0032, Decision 5).</summary>
    private ReadMode ExplicitMode => ((IReadModeSource)this).ExplicitReadMode(readOnly: null);

    /// <summary>Gets the mode of an implicit read: <c>Initialize</c> and <c>Get(id, association)</c>'s association, which promote nothing.</summary>
    private ReadMode ImplicitMode => ((IReadModeSource)this).ImplicitReadMode;

    /// <summary>
    /// Gets whether the user's transaction (a <see cref="SessionTransaction"/>, or the application's
    /// supplied one) is active, which flushing and entity staging both read.
    /// </summary>
    private bool InUserTransaction => _lifecycle.Current is not null;

    /// <summary>Gets the session's cascade pass, created when a flush or a delete first needs it.</summary>
    private CollectionCascadePass CascadePass => _cascade ??= new CollectionCascadePass(_trackers);

    /// <summary>
    /// Whether the cascade pass of this flush made an owner guard due (ADR-0024). Valid only after
    /// <see cref="CascadeCollections"/> or its async twin has run in the same flush: it reads what that
    /// pass recorded, which is why every flush runs the pass before it walks its writes.
    /// </summary>
    private bool GuardsDue => _cascade is { HasDueOwners: true };

    /// <summary>Gets the session's pessimistic locks (ADR-0020): a value over its connection, binder and user transaction.</summary>
    private PessimisticLocks Locks => new(_connection, _binder, this);

    /// <summary>Gets the session's explicit version increment (<see cref="LockMode.Force"/>, ADR-0020, Amendment 4): a value over the same parts.</summary>
    private ExplicitVersionIncrement Increments => new(_connection, _binder, this);

    /// <summary>Gets what reads the children of a collection, created when the first collection loads.</summary>
    private CollectionChildrenReader Children =>
        _children ??= new CollectionChildrenReader(this, _trackers, _binder);

    /// <summary>Gets what reads element collection rows, created when the first element bag loads.</summary>
    private ElementCollectionReader ElementChildren =>
        _elementChildren ??= new ElementCollectionReader(this, _binder);

    /// <summary>Gets what reads the targets of references, created when the first reference initializes.</summary>
    private ReferenceTargetsReader Targets =>
        _targets ??= new ReferenceTargetsReader(this, _trackers, _binder);

    public FlushMode FlushMode
    {
        get => _flushPolicy.Mode;
        set
        {
            ThrowIfUnusable();

            if (!Enum.IsDefined(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Unknown flush mode.");
            }

            _flushPolicy = FlushPolicy.For(value);
        }
    }

    public bool DefaultReadOnly
    {
        get => _defaultReadOnly;
        set
        {
            ThrowIfUnusable();
            _defaultReadOnly = value;
        }
    }

    /// <summary>
    /// Gets what the session's tracker of an entity type holds; for tests only, the one test-only
    /// seam of the session and its trackers (see <see cref="TrackerFootprint"/>).
    /// </summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <returns>The tracker's footprint.</returns>
    /// <exception cref="InvalidOperationException">The session made no tracker of the type.</exception>
    internal TrackerFootprint FootprintOf<TEntity>()
        where TEntity : class =>
        _trackers.ExistingFor<TEntity>()?.Footprint
        ?? throw new InvalidOperationException(
            $"The session has no tracker of '{typeof(TEntity).FullName}'."
        );

    public bool IsReadOnly<TEntity>(TEntity entity)
        where TEntity : class => TrackerOfTracked(entity).IsReadOnly(entity);

    public void SetReadOnly<TEntity>(TEntity entity, bool readOnly)
        where TEntity : class
    {
        var tracker = TrackerOfTracked(entity);

        // Links are written from the session's lists, which no tracker sees (ADR-0035).
        if (_trackers.IsWritingLinksOf(entity))
        {
            throw new InvalidOperationException(
                $"Cannot change the read-only mode of this '{typeof(TEntity).FullName}' while a flush is writing its links."
            );
        }

        tracker.SetReadOnly(entity, readOnly);
    }

    /// <summary>
    /// The tracker of an instance whose mode is read or set: the session must be usable and the type
    /// mapped, and a type with no tracker yet tracks no instance.
    /// </summary>
    /// <exception cref="InvalidOperationException">The session tracks no instance of the type.</exception>
    private EntityTracker<TEntity> TrackerOfTracked<TEntity>(TEntity entity)
        where TEntity : class
    {
        ThrowIfUnusable();
        ArgumentNullException.ThrowIfNull(entity);

        if (_trackers.ExistingFor<TEntity>() is { } tracker)
        {
            return tracker;
        }

        ThrowIfUnmapped<TEntity>();

        throw EntityTracker<TEntity>.HasNoMode(id: null);
    }

    public TEntity? Get<TEntity, TId>(TId id)
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        ThrowIfUnusable();

        var tracker = _trackers.For<TEntity, TId>();

        return tracker.TryFind(id, ExplicitMode, out var tracked) ? tracked : Load(tracker, id);
    }

    public ValueTask<TEntity?> GetAsync<TEntity, TId>(
        TId id,
        CancellationToken cancellationToken = default
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        ThrowIfUnusable();

        var tracker = _trackers.For<TEntity, TId>();

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<TEntity?>(cancellationToken);
        }

        if (tracker.TryFind(id, ExplicitMode, out var tracked))
        {
            return new ValueTask<TEntity?>(tracked);
        }

        return LoadAsync(tracker, id, cancellationToken);
    }

    public TEntity? Get<TEntity, TId>(TId id, Association<TEntity> fetch)
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        ThrowIfUnusable();

        var tracker = FetchingTracker<TEntity, TId>(fetch);

        if (tracker.TryFind(id, ExplicitMode, out var tracked))
        {
            if (tracked is not null)
            {
                fetch.Accept(
                    new AssociationInitialization<TEntity>(
                        tracked,
                        this,
                        tracker.Loaders.Associations
                    )
                );
            }

            return tracked;
        }

        // A miss is a statement: refused before the command is created or a converter binds the key.
        _connection.Guard.ThrowIfReading();

        var collectionFetch = fetch.Accept(
            new AssociationFetch<TEntity>(ScopeOf<TEntity>(), ImplicitMode)
        );
        var command = SelectByIdCommand(tracker, id);

        return FetchingQueryRun.Run<TEntity, TEntity?, UniqueEntity<TEntity, EntityRows<TEntity>>>(
            new UnflushedOrigin(this),
            command,
            new(new(tracker, _trackers.ColumnMapsOf<TEntity>(), command.CommandText, ExplicitMode)),
            [collectionFetch]
        );
    }

    public ValueTask<TEntity?> GetAsync<TEntity, TId>(
        TId id,
        Association<TEntity> fetch,
        CancellationToken cancellationToken = default
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        ThrowIfUnusable();

        var tracker = FetchingTracker<TEntity, TId>(fetch);

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<TEntity?>(cancellationToken);
        }

        if (tracker.TryFind(id, ExplicitMode, out var tracked))
        {
            return tracked is null
                ? new ValueTask<TEntity?>(tracked)
                : LoadTrackedAsync(tracked, tracker, fetch, cancellationToken);
        }

        // A usage error: refused before the command is created or a converter binds the key.
        _connection.Guard.ThrowIfReading();

        try
        {
            var collectionFetch = fetch.Accept(
                new AssociationFetch<TEntity>(ScopeOf<TEntity>(), ImplicitMode)
            );
            var command = SelectByIdCommand(tracker, id);

            return FetchingQueryRun.RunAsync<
                TEntity,
                TEntity?,
                UniqueEntity<TEntity, EntityRows<TEntity>>
            >(
                new UnflushedOrigin(this),
                command,
                new(
                    new(
                        tracker,
                        _trackers.ColumnMapsOf<TEntity>(),
                        command.CommandText,
                        ExplicitMode
                    )
                ),
                [collectionFetch],
                cancellationToken
            );
        }
        catch (Exception exception)
        {
            return ValueTask.FromException<TEntity?>(exception);
        }
    }

    public TEntity? Get<TEntity, TId>(TId id, LockMode lockMode)
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        if (lockMode == LockMode.Force)
        {
            ThrowIfUnusable();

            return Increments.Get(_trackers.For<TEntity, TId>(), id, ExplicitMode);
        }

        if (lockMode.RowLock() is not { } rowLock)
        {
            return Get<TEntity, TId>(id);
        }

        ThrowIfUnusable();

        return Locks.Get(_trackers.For<TEntity, TId>(), id, rowLock, ExplicitMode);
    }

    public ValueTask<TEntity?> GetAsync<TEntity, TId>(
        TId id,
        LockMode lockMode,
        CancellationToken cancellationToken = default
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        if (lockMode == LockMode.Force)
        {
            ThrowIfUnusable();

            return Increments.GetAsync(
                _trackers.For<TEntity, TId>(),
                id,
                ExplicitMode,
                cancellationToken
            );
        }

        if (lockMode.RowLock() is not { } rowLock)
        {
            return GetAsync<TEntity, TId>(id, cancellationToken);
        }

        ThrowIfUnusable();

        return Locks.GetAsync(
            _trackers.For<TEntity, TId>(),
            id,
            rowLock,
            ExplicitMode,
            cancellationToken
        );
    }

    public void Lock<TEntity>(TEntity entity, LockMode lockMode)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(entity);

        if (lockMode == LockMode.Force)
        {
            ThrowIfUnusable();
            Increments.Lock(_trackers.For<TEntity>(), entity);

            return;
        }

        if (lockMode.RowLock() is not { } rowLock)
        {
            return;
        }

        ThrowIfUnusable();
        Locks.Lock(_trackers.For<TEntity>(), entity, rowLock);
    }

    public ValueTask LockAsync<TEntity>(
        TEntity entity,
        LockMode lockMode,
        CancellationToken cancellationToken = default
    )
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(entity);

        if (lockMode == LockMode.Force)
        {
            ThrowIfUnusable();

            return Increments.LockAsync(_trackers.For<TEntity>(), entity, cancellationToken);
        }

        if (lockMode.RowLock() is not { } rowLock)
        {
            return ValueTask.CompletedTask;
        }

        ThrowIfUnusable();

        return Locks.LockAsync(_trackers.For<TEntity>(), entity, rowLock, cancellationToken);
    }

    public bool IsDirty()
    {
        ThrowIfUnusable();

        if (((IFlushTarget)this).HasPendingWrites())
        {
            return true;
        }

        _walkingEntries++;

        try
        {
            if (_trackers.NeedsCascadePass)
            {
                var inspection = new CollectionWriteInspection(_trackers);

                _trackers.CascadeCollections(inspection);

                if (inspection.HasWrites)
                {
                    return true;
                }
            }

            return _trackers.RefusesOwnership();
        }
        finally
        {
            _walkingEntries--;
        }
    }

    public void Add<TEntity>(TEntity entity)
        where TEntity : class
    {
        ThrowIfUnusable();
        ArgumentNullException.ThrowIfNull(entity);

        _trackers.For<TEntity>().Add(entity);
    }

    public void Delete<TEntity>(TEntity entity)
        where TEntity : class
    {
        ThrowIfUnusable();
        ArgumentNullException.ThrowIfNull(entity);

        var tracker = _trackers.For<TEntity>();

        if (!tracker.HasCollections)
        {
            CompactIfAllowed(tracker.Delete(entity));

            return;
        }

        var forgotten = false;

        _walkingEntries++;

        try
        {
            CascadePass.Delete(tracker, entity, out forgotten);
        }
        finally
        {
            _walkingEntries--;
            CompactIfAllowed(forgotten);
        }
    }

    private void CompactIfAllowed(bool forgotten)
    {
        if (
            forgotten
            && _walkingEntries == 0
            && !_connection.Guard.IsExecuting
            && !_trackers.IsWriting
        )
        {
            _trackers.CompactSparse();
        }
    }

    public bool Contains<TEntity>(TEntity entity)
        where TEntity : class
    {
        ThrowIfUnusable();
        ArgumentNullException.ThrowIfNull(entity);
        ThrowIfWalkingEntries();

        if (_trackers.ExistingFor<TEntity>() is { } tracker)
        {
            return tracker.Contains(entity);
        }

        ThrowIfUnmapped<TEntity>();

        return false;
    }

    public void Evict<TEntity>(TEntity entity)
        where TEntity : class
    {
        ThrowIfUnusable();
        ArgumentNullException.ThrowIfNull(entity);
        ThrowIfWalkingEntries();
        _connection.Guard.ThrowIfReading();

        if (_trackers.ExistingFor<TEntity>() is not { } tracker)
        {
            ThrowIfUnmapped<TEntity>();

            return;
        }

        tracker.Evict(entity, new EntityEviction(_trackers, cascadesMembers: true, _queuedRows));

        _cascade?.ForgetDetached();
        _trackers.CompactSparse();
    }

    public void Clear()
    {
        ThrowIfUnusable();
        ThrowIfWalkingEntries();
        _connection.Guard.ThrowIfReading();

        _queuedRows?.Clear();
        _trackers.Clear();
        _cascade?.Clear();
    }

    /// <summary>
    /// Refuses <c>Evict</c>, <c>Clear</c> and <c>Contains</c> while a flush or <c>IsDirty</c> walks
    /// the entries by index, and until an automatic flush's writes are accepted or rejected
    /// (ADR-0031, Decision 5).
    /// </summary>
    private void ThrowIfWalkingEntries()
    {
        if (_walkingEntries > 0 || _trackers.IsWriting)
        {
            throw new InvalidOperationException(
                "The session is flushing or checking whether it is dirty: Evict, Clear and Contains cannot run until it returns. Call them before or after the flush, not from code the flush calls."
            );
        }
    }

    /// <summary>Refuses a type the session has no tracker for when it is not mapped, as <c>Add</c> does.</summary>
    private void ThrowIfUnmapped<TEntity>()
        where TEntity : class => _catalog.ShapeOf<TEntity>();

    public void Flush()
    {
        ThrowIfUnusable();
        _connection.Guard.ThrowIfReading();

        if (WriteAll(intoImplicitTransaction: false))
        {
            _implicitTransaction.Commit();
            AcceptWrites();
        }
    }

    public async ValueTask FlushAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfUnusable();
        _connection.Guard.ThrowIfReading();
        cancellationToken.ThrowIfCancellationRequested();

        if (
            await WriteAllAsync(intoImplicitTransaction: false, cancellationToken)
                .ConfigureAwait(false)
        )
        {
            await _implicitTransaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            AcceptWrites();
        }
    }

    public void Initialize<TElement>(IEnumerable<TElement> collection)
    {
        var persistent = PersistentOf(collection);

        ThrowIfDiscarded();
        persistent.Initialize();
    }

    public ValueTask InitializeAsync<TElement>(
        IEnumerable<TElement> collection,
        CancellationToken cancellationToken = default
    )
    {
        var persistent = PersistentOf(collection);

        // Like LoadAsync, a session that must be discarded faults the task; the usage error above
        // throws, as the other usage errors of the async methods do.
        if (_lifecycle.IsDiscarded)
        {
            return ValueTask.FromException(MustBeDiscarded());
        }

        return cancellationToken.IsCancellationRequested
            ? ValueTask.FromCanceled(cancellationToken)
            : persistent.InitializeAsync(cancellationToken);
    }

    public void Initialize<TEntity>(TEntity owner, Association<TEntity> association)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(owner);

        InitializeOwners(OwnerToInitialize(owner, association), association);
    }

    public ValueTask InitializeAsync<TEntity>(
        TEntity owner,
        Association<TEntity> association,
        CancellationToken cancellationToken = default
    )
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(owner);

        return InitializeOwnersAsync(
            OwnerToInitialize(owner, association),
            association,
            cancellationToken
        );
    }

    public void Initialize<TEntity>(IEnumerable<TEntity> owners, Association<TEntity> association)
        where TEntity : class =>
        InitializeOwners(OwnersToInitialize(owners, association), association);

    private void InitializeOwners<TEntity>(List<TEntity> owners, Association<TEntity> association)
        where TEntity : class
    {
        if (owners.Count == 0)
        {
            return;
        }

        var scope = ScopeOf<TEntity>();

        StagedFetchRun.Run(
            association.Accept(new AssociationFetch<TEntity>(scope, ImplicitMode)),
            owners,
            scope
        );
    }

    public ValueTask InitializeAsync<TEntity>(
        IEnumerable<TEntity> owners,
        Association<TEntity> association,
        CancellationToken cancellationToken = default
    )
        where TEntity : class =>
        InitializeOwnersAsync(
            OwnersToInitialize(owners, association),
            association,
            cancellationToken
        );

    private ValueTask InitializeOwnersAsync<TEntity>(
        List<TEntity> owners,
        Association<TEntity> association,
        CancellationToken cancellationToken
    )
        where TEntity : class
    {
        if (owners.Count == 0)
        {
            return ValueTask.CompletedTask;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled(cancellationToken);
        }

        var scope = ScopeOf<TEntity>();

        return StagedFetchRun.RunAsync(
            association.Accept(new AssociationFetch<TEntity>(scope, ImplicitMode)),
            owners,
            scope,
            cancellationToken
        );
    }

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

    public ISQLQuery CreateSQLQuery(
        [InterpolatedStringHandlerArgument("")] ref SqlQueryHandler sql
    ) =>
        sql.IsPrepared
            ? sql.Complete(this)
            : throw new ArgumentException(SqlQueryHandler.NotPrepared, nameof(sql));

    public ICriteria<TEntity> Query<TEntity>()
        where TEntity : class
    {
        ThrowIfUnusable();

        return new SessionCriteria<TEntity>(
            new(this, _trackers.For<TEntity>(), _dialect, _binder, ScopeOf<TEntity>()),
            new(_catalog.CriteriaSourceOf<TEntity>())
        );
    }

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
                _trackers.Conversions,
                _catalog.MappedNames
            )
        );
    }

    public void Dispose() => _lifecycle.Dispose(_connection);

    public async ValueTask DisposeAsync() =>
        await _lifecycle.DisposeAsync(_connection).ConfigureAwait(false);

    void ITransactionOwner.FlushBeforeCommit() => _flushPolicy.BeforeCommit(this);

    ValueTask ITransactionOwner.FlushBeforeCommitAsync(CancellationToken cancellationToken) =>
        _flushPolicy.BeforeCommitAsync(this, cancellationToken);

    void ITransactionOwner.TransactionEnded(
        SessionTransaction transaction,
        TransactionOutcome outcome
    ) =>
        // A unit of work keeps snapshots of writes the database no longer holds after a rollback.
        _lifecycle.Ended(
            _connection,
            transaction,
            discardsSession: outcome != TransactionOutcome.Committed
        );

    void IQueryOrigin.ThrowIfUnusable() => ThrowIfUnusable();

    // No mode yet: a query without an explicit SetReadOnly reads in the session's DefaultReadOnly
    // as it is when the query runs, not when AddEntity is called, so Prepare resolves the mode
    // through this session as IReadModeSource each time it executes.
    ISQLQuery<TEntity> IEntityRowsSource.EntityQueryOf<TEntity>(
        DbCommand command,
        EntityRefresh refresh,
        bool? readOnly
    )
    {
        var rows = new EntityRows<TEntity>(
            _trackers.For<TEntity>(),
            _trackers.ColumnMapsOf<TEntity>(),
            command.CommandText,
            (IReadModeSource)this
        ).Refreshing(refresh);

        return new SqlEntityQuery<TEntity, EntityRows<TEntity>>(this, command, rows, readOnly);
    }

    RowReader<TResult> IRowReaderSource.RowReaderOf<TResult>(
        ResultTransformer<TResult> transformer,
        string commandText
    ) => transformer.CreateReader(_catalog, commandText);

    QueryExecution IQueryOrigin.ExecutionFor(StatementKind kind) =>
        _flushPolicy.ExecutionFor(kind, InUserTransaction);

    ValueTask IFlushTarget.FlushAsync(CancellationToken cancellationToken) =>
        FlushAsync(cancellationToken);

    bool IFlushTarget.HasPendingWrites() => _trackers.PendingWrites().HasNext();

    // A failed flush is settled the same way whether or not anything was sent (FailFlush).
    void IWriteTarget.BeforeSend() { }

    void IFlushTarget.VerifyStreamOwnership()
    {
        _trackers.BeginFlush();
        _trackers.VerifyOwnership();
    }

    bool IFlushTarget.FlushIntoImplicitTransaction() => WriteAll(intoImplicitTransaction: true);

    ValueTask<bool> IFlushTarget.FlushIntoImplicitTransactionAsync(
        CancellationToken cancellationToken
    ) => WriteAllAsync(intoImplicitTransaction: true, cancellationToken);

    void IFlushTarget.CommitImplicitTransaction()
    {
        _implicitTransaction.CommitBegun();
        AcceptWrites();
    }

    async ValueTask IFlushTarget.CommitImplicitTransactionAsync(CancellationToken cancellationToken)
    {
        await _implicitTransaction.CommitBegunAsync(cancellationToken).ConfigureAwait(false);
        AcceptWrites();
    }

    void IFlushTarget.RollBackImplicitTransaction()
    {
        RejectFlush();
        _implicitTransaction.TryRollback();
    }

    ValueTask IFlushTarget.RollBackImplicitTransactionAsync()
    {
        RejectFlush();

        return _implicitTransaction.TryRollbackAsync();
    }

    /// <summary>
    /// Loads one row by identifier through <see cref="QueryCommand"/>, whose boundary makes the
    /// user's transaction rollback-only when a driver I/O call fails (ADR-0006, Decision 10).
    /// Preparing the command and hydrating the row are client-side, so their failures leave it
    /// committable.
    /// </summary>
    /// <remarks>
    /// Never inlined: the miss path stays out of <see cref="Get{TEntity, TId}(TId)"/>, whose identity-map
    /// hit then keeps a small frame. Inlined, this method and <see cref="LoadAsync"/> nearly
    /// doubled the machine code of the hit path.
    /// </remarks>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private TEntity? Load<TEntity, TId>(EntityTracker<TEntity, TId> tracker, TId id)
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        // A miss is a statement: refused while another executes, before the command is created or
        // a converter binds the key (ADR-0006, Decision 11).
        _connection.Guard.ThrowIfReading();

        return SelectById(tracker, id)
            .Read<TEntity?, EntityById<TEntity, TId>>(
                new EntityById<TEntity, TId>(tracker, id, ExplicitMode),
                CommandBehavior.SingleRow
            );
    }

    /// <summary>Loads one row by identifier, asynchronously; see <see cref="Load"/>.</summary>
    /// <remarks>
    /// A failure to prepare the command (the binder, a converter) faults the returned task instead
    /// of throwing from the call: <see cref="ISession.GetAsync{TEntity, TId}(TId, CancellationToken)"/> throws
    /// synchronously only for usage errors.
    /// </remarks>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private ValueTask<TEntity?> LoadAsync<TEntity, TId>(
        EntityTracker<TEntity, TId> tracker,
        TId id,
        CancellationToken cancellationToken
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        // A usage error, so it throws from GetAsync itself, as its other usage errors do.
        _connection.Guard.ThrowIfReading();

        try
        {
            return SelectById(tracker, id)
                .ReadAsync<TEntity?, EntityById<TEntity, TId>>(
                    new EntityById<TEntity, TId>(tracker, id, ExplicitMode),
                    CommandBehavior.SingleRow,
                    cancellationToken
                );
        }
        catch (Exception exception)
        {
            return ValueTask.FromException<TEntity?>(exception);
        }
    }

    /// <summary>The tracker of a <c>Get</c> with a fetch, once the descriptor was validated against it, before any lookup.</summary>
    private EntityTracker<TEntity, TId> FetchingTracker<TEntity, TId>(Association<TEntity> fetch)
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        ArgumentNullException.ThrowIfNull(fetch);

        var tracker = _trackers.For<TEntity, TId>();

        fetch.Validate(_catalog.ShapeOf<TEntity>(), tracker.Loaders.Associations);

        return tracker;
    }

    private async ValueTask<TEntity?> LoadTrackedAsync<TEntity, TId>(
        TEntity tracked,
        EntityTracker<TEntity, TId> tracker,
        Association<TEntity> fetch,
        CancellationToken cancellationToken
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        await fetch
            .Accept(
                new AsyncAssociationInitialization<TEntity>(
                    tracked,
                    this,
                    tracker.Loaders.Associations,
                    cancellationToken
                )
            )
            .ConfigureAwait(false);

        return tracked;
    }

    /// <summary>Prepares the select of one identifier, CPU only; a failure to prepare disposes the command.</summary>
    private DbCommand SelectByIdCommand<TEntity, TId>(EntityTracker<TEntity, TId> tracker, TId id)
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        var command = _connection.CreateCommand();

        try
        {
            tracker.PrepareSelectById(id, command, _binder);

            return command;
        }
        catch
        {
            command.Dispose();

            throw;
        }
    }

    /// <summary>
    /// Prepares the select of one identifier, CPU only, and hands its command to the
    /// <see cref="QueryCommand"/> that executes and disposes it. A failure to prepare disposes it
    /// here.
    /// </summary>
    private QueryCommand SelectById<TEntity, TId>(EntityTracker<TEntity, TId> tracker, TId id)
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        return new QueryCommand(_connection, SelectByIdCommand(tracker, id), this);
    }

    /// <summary>
    /// Issues every pending write through the execution <see cref="WriteExecutionFactory"/> picks
    /// from the number of writes (the lookahead decides one or several before anything executes),
    /// the user's transaction and the provider's batching. On failure it reverts the writes, rolls
    /// the implicit transaction back if one began and rethrows the original exception.
    /// </summary>
    /// <param name="intoImplicitTransaction">
    /// Whether to begin the implicit transaction before the first write and write in it, even a
    /// single write, so a native statement that follows joins it (ADR-0006, Decision 9); the caller
    /// then commits or rolls it back.
    /// </param>
    /// <returns>Whether there was anything to write.</returns>
    private bool WriteAll(bool intoImplicitTransaction)
    {
        _walkingEntries++;

        try
        {
            _trackers.BeginFlush();
            CascadeCollections();

            // The flush is a statement too (ADR-0006, Decision 11): a converter that calls back into
            // the session while a write binds is refused, so it cannot end the writes' transaction.
            _connection.Guard.Enter();

            var writes = _trackers.PendingWritesAfterCascade(GuardsDue);

            try
            {
                _trackers.VerifyOwnership();

                var readsLinks = JoinCoalescing.Apply(_trackers.Joins, this);
                var first = writes.Next();

                if (!first.Exists)
                {
                    _cascade?.Accepted();

                    return false;
                }

                if (intoImplicitTransaction)
                {
                    _implicitTransaction.EnsureStarted();
                }

                var execution = _writeExecutions.For<PendingWriteCursor>(
                    ProfileOf(writes, first, intoImplicitTransaction, readsLinks)
                );

                _connection.BeginFlush();
                execution.Execute(this, ref writes, first);
                EndFlushObservation(failure: null);

                return true;
            }
            catch (Exception failure)
            {
                EndFlushObservation(failure);
                FailFlush();
                _implicitTransaction.TryRollback();

                throw;
            }
            finally
            {
                _connection.Guard.Exit();
            }
        }
        finally
        {
            _walkingEntries--;
        }
    }

    /// <summary>Issues every pending write asynchronously; see <see cref="WriteAll"/>.</summary>
    private async ValueTask<bool> WriteAllAsync(
        bool intoImplicitTransaction,
        CancellationToken cancellationToken
    )
    {
        _walkingEntries++;

        try
        {
            _trackers.BeginFlush();
            await CascadeCollectionsAsync(cancellationToken).ConfigureAwait(false);

            _connection.Guard.Enter();

            var writes = _trackers.PendingWritesAfterCascade(GuardsDue);

            try
            {
                _trackers.VerifyOwnership();

                var readsLinks = await JoinCoalescing
                    .ApplyAsync(_trackers.Joins, this, cancellationToken)
                    .ConfigureAwait(false);

                var first = writes.Next();

                if (!first.Exists)
                {
                    _cascade?.Accepted();

                    return false;
                }

                if (intoImplicitTransaction)
                {
                    await _implicitTransaction
                        .EnsureStartedAsync(cancellationToken)
                        .ConfigureAwait(false);
                }

                var execution = _writeExecutions.For<PendingWriteCursor>(
                    ProfileOf(writes, first, intoImplicitTransaction, readsLinks)
                );

                _connection.BeginFlush();

                await execution
                    .ExecuteAsync(this, writes, first, cancellationToken)
                    .ConfigureAwait(false);

                EndFlushObservation(failure: null);

                return true;
            }
            catch (Exception failure)
            {
                EndFlushObservation(failure);
                FailFlush();
                await _implicitTransaction.TryRollbackAsync().ConfigureAwait(false);

                throw;
            }
            finally
            {
                _connection.Guard.Exit();
            }
        }
        finally
        {
            _walkingEntries--;
        }
    }

    /// <summary>
    /// Ends the observation of a flush (ADR-0028, Decision 5), counting the tracked entities only
    /// when a flush is observed.
    /// </summary>
    private void EndFlushObservation(Exception? failure)
    {
        if (_connection.ObservesFlush)
        {
            _connection.EndFlush(_trackers.TrackedEntities(), failure);
        }
    }

    /// <summary>
    /// Describes the flush for <see cref="WriteExecutionFactory"/>. The lookahead for a checked write
    /// (an update or a delete, ADR-0019) runs only when it can matter: several writes, no transaction
    /// yet and a provider whose factory would pick an atomic batch.
    /// </summary>
    private FlushProfile ProfileOf(
        in PendingWriteCursor writes,
        in PendingWrite first,
        bool intoImplicitTransaction,
        bool readsLinks
    )
    {
        var several = writes.HasNext();

        // A delete of several links with one statement must be able to take them all back, even as
        // the only write (ADR-0035).
        var inTransaction = intoImplicitTransaction || InUserTransaction || readsLinks;

        var mayHaveCheckedWrite =
            several && !inTransaction && _writeExecutions.NeedsCheckedWriteLookahead;

        return new FlushProfile(
            Several: several,
            InTransaction: inTransaction,
            HasCheckedWrite: mayHaveCheckedWrite && HasCheckedWrite(writes, first),
            ReadsVersions: _trackers.HasGeneratedVersions || readsLinks
        );
    }

    /// <summary>Whether the flush has an update or a delete, the first write included (every one is checked, ADR-0019).</summary>
    private static bool HasCheckedWrite(in PendingWriteCursor writes, in PendingWrite first) =>
        first.Kind.ChecksRows() || writes.HasCheckedWrite();

    /// <summary>
    /// The collection cascade pass of a flush (ADR-0009, Decision 5), before the statement guard is
    /// entered and before any write is marked. A session with no entity type that owns collections
    /// skips it with one check.
    /// </summary>
    private void CascadeCollections()
    {
        if (_trackers.NeedsCascadePass)
        {
            CascadePass.Run();
        }
    }

    /// <summary>The cascade pass of a flush, asynchronously; see <see cref="CascadeCollections"/>.</summary>
    private ValueTask CascadeCollectionsAsync(CancellationToken cancellationToken) =>
        _trackers.NeedsCascadePass
            ? CascadePass.RunAsync(cancellationToken)
            : ValueTask.CompletedTask;

    /// <summary>Settles the trackers' entries and the collections the cascade pass touched after a successful flush.</summary>
    private void AcceptWrites()
    {
        // Accepting hands the domain's own lists to the bags, so it is a walk of the entries too.
        _walkingEntries++;

        try
        {
            // Settle bags before trackers forget deleted entries: a member deleted in this flush
            // must still report EntityStanding.Removed so KeepUntrackedQueued drops it instead of
            // keeping it in an unloaded bag as Untracked.
            _cascade?.Accepted();
            _trackers.AcceptWrites(_queuedRows);
        }
        catch (Exception failure)
        {
            Discard();
            FailFlush();

            if (failure is OutOfMemoryException)
            {
                throw;
            }

            throw AcceptanceFailure.ForSession(failure, InUserTransaction);
        }
        finally
        {
            _walkingEntries--;
        }

        // A flushed delete leaves a forgotten slot too (ADR-0031, Decision 6); a statement that
        // still executes may hold indices, so the next accepted flush or Evict compacts instead.
        if (!_connection.Guard.IsExecuting)
        {
            _trackers.CompactSparse();
        }
    }

    List<TChild> ICollectionSource.ReadChildren<TChild>(
        string select,
        ICollectionOwnerKey ownerKey,
        object owner,
        ICollectionScopeBinder? scope
    ) => Children.ReadChildren<TChild>(select, ownerKey, owner, scope);

    void ICollectionSource.ThrowIfCannotLoad() => Children.ThrowIfCannotLoad();

    void IElementCollectionSource.ThrowIfCannotLoad() => ElementChildren.ThrowIfCannotLoad();

    List<TElement> IElementCollectionSource.ReadElements<TElement>(
        string select,
        ICollectionOwnerKey ownerKey,
        object owner,
        ElementCollectionEdge edge,
        ITenantBinder ownerTenant
    ) => ElementChildren.ReadElements<TElement>(select, ownerKey, owner, edge, ownerTenant);

    ValueTask<List<TElement>> IElementCollectionSource.ReadElementsAsync<TElement>(
        string select,
        ICollectionOwnerKey ownerKey,
        object owner,
        ElementCollectionEdge edge,
        ITenantBinder ownerTenant,
        CancellationToken cancellationToken
    ) =>
        ElementChildren.ReadElementsAsync<TElement>(
            select,
            ownerKey,
            owner,
            edge,
            ownerTenant,
            cancellationToken
        );

    List<TElement>[] IElementCollectionSource.ReadElementsBatch<TElement>(
        CollectionBatchRequest request,
        ElementCollectionEdge edge,
        ITenantBinder ownerTenant
    ) => ElementChildren.ReadElementsBatch<TElement>(request, edge, ownerTenant);

    ValueTask<List<TElement>[]> IElementCollectionSource.ReadElementsBatchAsync<TElement>(
        CollectionBatchRequest request,
        ElementCollectionEdge edge,
        ITenantBinder ownerTenant,
        CancellationToken cancellationToken
    ) =>
        ElementChildren.ReadElementsBatchAsync<TElement>(
            request,
            edge,
            ownerTenant,
            cancellationToken
        );

    List<TElement>[] IElementCollectionFetchSource.FetchElements<TElement>(
        CollectionBatchRequest request,
        ElementCollectionEdge edge,
        ITenantBinder ownerTenant
    ) => ElementChildren.FetchElements<TElement>(request, edge, ownerTenant);

    ValueTask<List<TElement>[]> IElementCollectionFetchSource.FetchElementsAsync<TElement>(
        CollectionBatchRequest request,
        ElementCollectionEdge edge,
        ITenantBinder ownerTenant,
        CancellationToken cancellationToken
    ) =>
        ElementChildren.FetchElementsAsync<TElement>(request, edge, ownerTenant, cancellationToken);

    List<TChild>[] ICollectionSource.ReadChildrenBatch<TChild>(CollectionBatchRequest request) =>
        Children.ReadChildrenBatch<TChild>(request);

    ValueTask<List<TChild>[]> ICollectionSource.ReadChildrenBatchAsync<TChild>(
        CollectionBatchRequest request,
        CancellationToken cancellationToken
    ) => Children.ReadChildrenBatchAsync<TChild>(request, cancellationToken);

    List<TChild>[] ICollectionFetchSource.FetchChildren<TChild>(
        CollectionBatchRequest request,
        CallStaging? staging,
        ReadMode mode
    ) => Children.FetchChildren<TChild>(request, staging, mode);

    ValueTask<List<TChild>[]> ICollectionFetchSource.FetchChildrenAsync<TChild>(
        CollectionBatchRequest request,
        CallStaging? staging,
        ReadMode mode,
        CancellationToken cancellationToken
    ) => Children.FetchChildrenAsync<TChild>(request, staging, mode, cancellationToken);

    IOwnerLinks<TChild> ICollectionSource.OwnerLinksOf<TChild>() => _trackers.For<TChild>();

    EntityStanding ICollectionSource.StandingOf<TChild>(TChild child) =>
        _trackers.ExistingFor<TChild>()?.StandingOf(child) ?? EntityStanding.Untracked;

    OwningJoin<TChild> ICollectionSource.CreateJoin<TChild>() =>
        _trackers.For<TChild>().CreateJoin();

    void ICollectionSource.EnsureChild<TChild>(TChild child) =>
        _trackers.For<TChild>().EnsureMembership(child, TenantOperations.QueuedMembership);

    void IQueuedRowRegistry.Track<TChild>(IQueuedRowBag<TChild> bag) =>
        (_queuedRows ??= new QueuedRowRegistry()).Track(bag);

    void IQueuedRowRegistry.Untrack<TChild>(IQueuedRowBag<TChild> bag) => _queuedRows?.Untrack(bag);

    void IQueuedRowRegistry.RemoveEvicted<TEntity>(TEntity entity) =>
        _queuedRows?.RemoveEvicted(entity);

    void IQueuedRowRegistry.DetachOwnedBy(object owner) => _queuedRows?.DetachOwnedBy(owner);

    ValueTask<List<TChild>> ICollectionSource.ReadChildrenAsync<TChild>(
        string select,
        ICollectionOwnerKey ownerKey,
        object owner,
        ICollectionScopeBinder? scope,
        CancellationToken cancellationToken
    ) => Children.ReadChildrenAsync<TChild>(select, ownerKey, owner, scope, cancellationToken);

    /// <summary>
    /// Returns every entry the flush wrote to pending and tells the user's transaction it failed
    /// inside it (rollback-only, or the discard of a supplied session): some of its writes may have
    /// reached the database.
    /// </summary>
    private void FailFlush()
    {
        RejectFlush();
        _lifecycle.FailedInside();
    }

    /// <summary>
    /// Returns every entry the flush wrote to pending, clears every guard it flagged, and makes the
    /// cascade pass forget the owners it recorded (ADR-0024): nothing stays flagged after a failed flush.
    /// </summary>
    private void RejectFlush()
    {
        _trackers.RejectWrites();
        _cascade?.Rejected();
    }

    private void Discard() => _lifecycle.Discard();

    /// <summary>
    /// What every <c>Initialize</c> call checks before it looks at its owners: the session is usable
    /// and no statement of it reads, and the descriptor describes the entity (ADR-0022, Decision 4).
    /// </summary>
    /// <returns>The tracker of the entity.</returns>
    private EntityTracker<TEntity> InitializationTracker<TEntity>(Association<TEntity> association)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(association);
        ThrowIfUnusable();
        _connection.Guard.ThrowIfReading();

        var tracker = _trackers.For<TEntity>();

        association.Validate(_catalog.ShapeOf<TEntity>(), tracker.Loaders.Associations);

        return tracker;
    }

    /// <summary>The distinct owners of an <c>Initialize</c> call, each valid for the session.</summary>
    private List<TEntity> OwnersToInitialize<TEntity>(
        IEnumerable<TEntity> owners,
        Association<TEntity> association
    )
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(owners);

        return InitializationOwners.Distinct(owners, InitializationTracker(association));
    }

    /// <summary>The one owner of an <c>Initialize</c> call, checked like many, without enumerating anything.</summary>
    private List<TEntity> OwnerToInitialize<TEntity>(
        TEntity owner,
        Association<TEntity> association
    )
        where TEntity : class =>
        InitializationOwners.Only(owner, InitializationTracker(association));

    /// <summary>What an <c>Initialize</c> call or a query's fetch takes from the session for an entity type.</summary>
    private AssociationLoadScope ScopeOf<TEntity>()
        where TEntity : class =>
        new(
            _trackers,
            Targets,
            _trackers.For<TEntity>().Loaders,
            InUserTransaction,
            TenantIdentifier
        );

    private void ThrowIfUnusable()
    {
        _lifecycle.ThrowIfDisposed(this);
        ThrowIfDiscarded();
    }

    private void ThrowIfDiscarded()
    {
        if (_lifecycle.IsDiscarded)
        {
            throw MustBeDiscarded();
        }
    }

    private static InvalidOperationException MustBeDiscarded() =>
        new(
            "The session must be discarded: a database call failed inside its transaction, its transaction rolled back or ended with an unknown outcome, or an applied write could not be accepted (for example, a missing generated version or a failing value converter), so its tracked entities may no longer match the database. Dispose it and open a new session."
        );

    /// <summary>Finds the collection Torpor manages behind what the caller passed, which must be this session's.</summary>
    private IPersistentCollection PersistentOf<TElement>(IEnumerable<TElement> collection)
    {
        ArgumentNullException.ThrowIfNull(collection);

        var persistent =
            collection as IPersistentCollection
            ?? throw new ArgumentException(
                "Only a collection that Torpor manages can be initialized: pass the field or the property that returns it, not a wrapper such as AsReadOnly().",
                nameof(collection)
            );

        return persistent.IsLoadedBy(this)
            ? persistent
            : throw new ArgumentException(
                "The collection belongs to another session: initialize it with the session that loaded it, or Add or Delete its owner in this one first.",
                nameof(collection)
            );
    }
}
