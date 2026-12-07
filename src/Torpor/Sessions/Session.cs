using System;
using System.Collections.Generic;
using System.Data;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Flushing;
using Torpor.Sessions.Loading;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Tracking;
using Torpor.Sessions.Transactions;
using Torpor.Sessions.Writes;
using Torpor.Sql.Binding;
using Torpor.Sql.Providers;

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
        IQueryOrigin,
        IEntityRowsSource,
        ILoaderSession,
        ICascadeTrackers
{
    private readonly WriteExecutionFactory _writeExecutions;
    private readonly IParameterBinder _binder;
    private readonly SessionConnection _connection;
    private readonly ImplicitTransaction _implicitTransaction;
    private readonly AutocommitOutcome _autocommit;
    private readonly EntityTrackers _trackers;

    private FlushPolicy _flushPolicy = AutoFlushPolicy.Instance;
    private CollectionCascade? _cascade;
    private SessionTransaction? _transaction;
    private bool _disposed;
    private bool _discarded;

    public Session(
        DatabaseProvider provider,
        CompiledCatalog catalog,
        WriteExecutionFactory writeExecutions
    )
    {
        var discard = Discard;

        _writeExecutions = writeExecutions;
        _binder = provider.Binder;
        _connection = new SessionConnection(provider.DataSource);
        _implicitTransaction = new ImplicitTransaction(_connection, discard);
        _autocommit = new AutocommitOutcome(_connection, provider.FailureClassifier, discard);
        _trackers = new EntityTrackers(catalog, this);
    }

    bool ILoaderSession.IsDisposed => _disposed;

    ICascadeMembers<TChild> ICascadeTrackers.MembersOf<TChild>() => _trackers.For<TChild>();

    SessionConnection IWriteTarget.Connection => _connection;

    IParameterBinder IWriteTarget.Binder => _binder;

    ImplicitTransaction IWriteTarget.ImplicitTransaction => _implicitTransaction;

    AutocommitOutcome IWriteTarget.Autocommit => _autocommit;

    SessionTransaction? IUserTransactionSource.Current => _transaction;

    SessionConnection IQueryOrigin.Connection => _connection;

    IUserTransactionSource IQueryOrigin.Transactions => this;

    IFlushTarget IQueryOrigin.Flushing => this;

    bool IQueryOrigin.InExplicitTransaction => InExplicitTransaction;

    /// <summary>Gets whether the user began an explicit transaction, which flushing and entity staging both read.</summary>
    private bool InExplicitTransaction => _transaction is not null;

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

    public TEntity? Get<TEntity, TId>(TId id)
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        ThrowIfUnusable();

        var tracker = _trackers.For<TEntity, TId>();

        return tracker.TryFind(id, out var tracked) ? tracked : Load(tracker, id);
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

        if (tracker.TryFind(id, out var tracked))
        {
            return new ValueTask<TEntity?>(tracked);
        }

        return LoadAsync(tracker, id, cancellationToken);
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

        _trackers.For<TEntity>().Delete(entity);
    }

    public void Flush()
    {
        ThrowIfUnusable();
        _connection.Guard.ThrowIfReading();
        WriteAll(intoImplicitTransaction: false);
        _implicitTransaction.Commit();
        AcceptWrites();
    }

    public async ValueTask FlushAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfUnusable();
        _connection.Guard.ThrowIfReading();
        cancellationToken.ThrowIfCancellationRequested();
        await WriteAllAsync(intoImplicitTransaction: false, cancellationToken)
            .ConfigureAwait(false);
        await _implicitTransaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        AcceptWrites();
    }

    public void Initialize<TElement>(IEnumerable<TElement> collection)
        where TElement : class
    {
        ThrowIfUnusable();
        PersistentOf(collection).Initialize();
    }

    public ValueTask InitializeAsync<TElement>(
        IEnumerable<TElement> collection,
        CancellationToken cancellationToken = default
    )
        where TElement : class
    {
        ThrowIfUnusable();

        var persistent = PersistentOf(collection);

        return cancellationToken.IsCancellationRequested
            ? ValueTask.FromCanceled(cancellationToken)
            : persistent.InitializeAsync(cancellationToken);
    }

    public ISessionTransaction BeginTransaction()
    {
        ThrowIfUnusable();
        _connection.Guard.ThrowIfReading();

        _transaction = new SessionTransaction(this, _connection, _connection.BeginTransaction());

        return _transaction;
    }

    public async ValueTask<ISessionTransaction> BeginTransactionAsync(
        CancellationToken cancellationToken = default
    )
    {
        ThrowIfUnusable();
        _connection.Guard.ThrowIfReading();
        cancellationToken.ThrowIfCancellationRequested();

        var transaction = await _connection
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        _transaction = new SessionTransaction(this, _connection, transaction);

        return _transaction;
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
            new SqlQuery(this, this, _connection.CreateCommand(), _binder, _trackers.Conversions)
        );
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        // Refused while a statement executes (ADR-0006, Decision 11): disposing the connection and
        // the transactions under the running call would leave it committing or rolling back
        // disposed objects.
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

        // Refused while a statement executes (ADR-0006, Decision 11): disposing the connection and
        // the transactions under the running call would leave it committing or rolling back
        // disposed objects.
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

    void ITransactionOwner.FlushBeforeCommit() => _flushPolicy.BeforeCommit(this);

    ValueTask ITransactionOwner.FlushBeforeCommitAsync(CancellationToken cancellationToken) =>
        _flushPolicy.BeforeCommitAsync(this, cancellationToken);

    void ITransactionOwner.TransactionEnded(SessionTransaction transaction, bool committed)
    {
        _connection.Detach(transaction.Transaction);

        if (ReferenceEquals(_transaction, transaction))
        {
            _transaction = null;
        }

        if (!committed)
        {
            Discard();
        }
    }

    void IQueryOrigin.ThrowIfUnusable() => ThrowIfUnusable();

    EntityRows<TEntity> IEntityRowsSource.EntityRowsOf<TEntity>(string commandText) =>
        new(_trackers.For<TEntity>(), _trackers.ColumnMapsOf<TEntity>(), commandText);

    QueryExecution IQueryOrigin.ExecutionFor(StatementKind kind) =>
        _flushPolicy.ExecutionFor(kind, InExplicitTransaction);

    ValueTask IFlushTarget.FlushAsync(CancellationToken cancellationToken) =>
        FlushAsync(cancellationToken);

    bool IFlushTarget.HasPendingWrites() => _trackers.PendingWrites().HasNext();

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
        _trackers.RejectWrites();
        _implicitTransaction.TryRollback();
    }

    ValueTask IFlushTarget.RollBackImplicitTransactionAsync()
    {
        _trackers.RejectWrites();

        return _implicitTransaction.TryRollbackAsync();
    }

    /// <summary>
    /// Loads one row by identifier through <see cref="QueryCommand"/>, whose boundary makes the
    /// user's transaction rollback-only when a driver I/O call fails (ADR-0006, Decision 10).
    /// Preparing the command and hydrating the row are client-side, so their failures leave it
    /// committable.
    /// </summary>
    /// <remarks>
    /// Never inlined: the miss path stays out of <see cref="Get{TEntity, TId}"/>, whose identity-map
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
                new EntityById<TEntity, TId>(tracker, id),
                CommandBehavior.SingleRow
            );
    }

    /// <summary>Loads one row by identifier, asynchronously; see <see cref="Load"/>.</summary>
    /// <remarks>
    /// A failure to prepare the command (the binder, a converter) faults the returned task instead
    /// of throwing from the call: <see cref="ISession.GetAsync{TEntity, TId}"/> throws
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
                    new EntityById<TEntity, TId>(tracker, id),
                    CommandBehavior.SingleRow,
                    cancellationToken
                );
        }
        catch (Exception exception)
        {
            return ValueTask.FromException<TEntity?>(exception);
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
        var command = _connection.CreateCommand();

        try
        {
            tracker.PrepareSelectById(id, command, _binder);
        }
        catch
        {
            command.Dispose();

            throw;
        }

        return new QueryCommand(_connection, command, this);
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
        CascadeCollections();

        // The flush is a statement too (ADR-0006, Decision 11): a converter that calls back into
        // the session while a write binds is refused, so it cannot end the writes' transaction.
        _connection.Guard.Enter();

        var writes = _trackers.PendingWrites();

        try
        {
            var first = writes.Next();

            if (!first.Exists)
            {
                return false;
            }

            if (intoImplicitTransaction)
            {
                _implicitTransaction.EnsureStarted();
            }

            var execution = _writeExecutions.For(
                writes.HasNext(),
                intoImplicitTransaction || _transaction is not null
            );

            execution.Execute(this, ref writes, first);

            return true;
        }
        catch
        {
            FailFlush();
            _implicitTransaction.TryRollback();

            throw;
        }
        finally
        {
            _connection.Guard.Exit();
        }
    }

    /// <summary>Issues every pending write asynchronously; see <see cref="WriteAll"/>.</summary>
    private async ValueTask<bool> WriteAllAsync(
        bool intoImplicitTransaction,
        CancellationToken cancellationToken
    )
    {
        await CascadeCollectionsAsync(cancellationToken).ConfigureAwait(false);

        _connection.Guard.Enter();

        var writes = _trackers.PendingWrites();

        try
        {
            var first = writes.Next();

            if (!first.Exists)
            {
                return false;
            }

            if (intoImplicitTransaction)
            {
                await _implicitTransaction
                    .EnsureStartedAsync(cancellationToken)
                    .ConfigureAwait(false);
            }

            var execution = _writeExecutions.For(
                writes.HasNext(),
                intoImplicitTransaction || _transaction is not null
            );

            await execution
                .ExecuteAsync(this, writes, first, cancellationToken)
                .ConfigureAwait(false);

            return true;
        }
        catch
        {
            FailFlush();
            await _implicitTransaction.TryRollbackAsync().ConfigureAwait(false);

            throw;
        }
        finally
        {
            _connection.Guard.Exit();
        }
    }

    /// <summary>
    /// The collection cascade pass of a flush (ADR-0009, Decision 5): it turns membership into
    /// <c>Add</c> and <c>Delete</c> calls on the trackers, before the statement guard is entered and
    /// before any write is marked, repeating while a round changes something, because a cascaded
    /// child can own collections too. A delete cascade through a collection that is not loaded
    /// loads it between rounds, outside the pass, so this method and its async twin differ only there.
    /// A session with no entity type that owns collections skips it with one check.
    /// </summary>
    private void CascadeCollections()
    {
        if (!_trackers.HasCollectionOwners)
        {
            return;
        }

        var cascade = _cascade ??= new CollectionCascade(this);

        cascade.Begin();

        do
        {
            cascade.BeginRound();
            _trackers.CascadeCollections(cascade);

            var pending = cascade.TakeUninitialized();

            foreach (var collection in pending)
            {
                collection.Initialize();
            }

            if (pending.Length == 0 && !cascade.Changed)
            {
                return;
            }
        } while (true);
    }

    /// <summary>The cascade pass of a flush, asynchronously; see <see cref="CascadeCollections"/>.</summary>
    private async ValueTask CascadeCollectionsAsync(CancellationToken cancellationToken)
    {
        if (!_trackers.HasCollectionOwners)
        {
            return;
        }

        var cascade = _cascade ??= new CollectionCascade(this);

        cascade.Begin();

        do
        {
            cascade.BeginRound();
            _trackers.CascadeCollections(cascade);

            var pending = cascade.TakeUninitialized();

            foreach (var collection in pending)
            {
                await collection.InitializeAsync(cancellationToken).ConfigureAwait(false);
            }

            if (pending.Length == 0 && !cascade.Changed)
            {
                return;
            }
        } while (true);
    }

    /// <summary>Settles the trackers' entries and the collections the cascade pass touched after a successful flush.</summary>
    private void AcceptWrites()
    {
        _trackers.AcceptWrites();
        _cascade?.Accepted();
    }

    private static IPersistentCollection PersistentOf<TElement>(IEnumerable<TElement> collection)
        where TElement : class =>
        collection as IPersistentCollection
        ?? throw new ArgumentException(
            "Only a collection that Torpor manages can be initialized: pass the field or the property that returns it, not a wrapper such as AsReadOnly().",
            nameof(collection)
        );

    IList<TChild> ILoaderSession.ReadChildren<TChild>(
        string select,
        ICollectionOwnerKey ownerKey,
        object owner
    )
    {
        ThrowIfUnusable();
        _connection.Guard.ThrowIfReading();

        var query = ChildrenQuery(select, ownerKey, owner);

        var rows = new EntityRows<TChild>(
            _trackers.For<TChild>(),
            _trackers.ColumnMapsOf<TChild>(),
            select
        );

        var children = InExplicitTransaction ? ReadJoined(query, rows) : ReadStaged(query, rows);

        return WithoutRemoved(children);
    }

    async ValueTask<IList<TChild>> ILoaderSession.ReadChildrenAsync<TChild>(
        string select,
        ICollectionOwnerKey ownerKey,
        object owner,
        CancellationToken cancellationToken
    )
    {
        ThrowIfUnusable();
        _connection.Guard.ThrowIfReading();
        cancellationToken.ThrowIfCancellationRequested();

        var query = ChildrenQuery(select, ownerKey, owner);

        var rows = new EntityRows<TChild>(
            _trackers.For<TChild>(),
            _trackers.ColumnMapsOf<TChild>(),
            select
        );

        var children = InExplicitTransaction
            ? await ReadJoinedAsync(query, rows, cancellationToken).ConfigureAwait(false)
            : await ReadStagedAsync(query, rows, cancellationToken).ConfigureAwait(false);

        return WithoutRemoved(children);
    }

    /// <summary>Prepares the select of a collection's children, CPU only; a failure to prepare disposes the command.</summary>
    private QueryCommand ChildrenQuery(string select, ICollectionOwnerKey ownerKey, object owner)
    {
        var command = _connection.CreateCommand();

        try
        {
            command.CommandText = select;
            ownerKey.Bind(owner, new ParameterSink(command.Parameters, _binder));
        }
        catch
        {
            command.Dispose();

            throw;
        }

        return new QueryCommand(_connection, command, this);
    }

    /// <summary>Reads rows inside the user's transaction: they join the identity map as they are read.</summary>
    private static IList<TChild> ReadJoined<TChild>(QueryCommand query, EntityRows<TChild> rows)
        where TChild : class =>
        new MaterializedRows<IList<TChild>, EntityList<TChild>>(
            new EntityList<TChild>(rows.Staged(false)),
            CommandBehavior.Default
        ).Execute(query);

    private static ValueTask<IList<TChild>> ReadJoinedAsync<TChild>(
        QueryCommand query,
        EntityRows<TChild> rows,
        CancellationToken cancellationToken
    )
        where TChild : class =>
        new MaterializedRows<IList<TChild>, EntityList<TChild>>(
            new EntityList<TChild>(rows.Staged(false)),
            CommandBehavior.Default
        ).ExecuteAsync(query, cancellationToken);

    /// <summary>Reads rows outside a transaction: new entities are staged and tracked only when the call succeeded (ADR-0006, Decision 9).</summary>
    private static IList<TChild> ReadStaged<TChild>(QueryCommand query, EntityRows<TChild> rows)
        where TChild : class
    {
        var statement = new StagedRows<IList<TChild>, EntityList<TChild>>(
            new EntityList<TChild>(rows.Staged(true)),
            CommandBehavior.Default
        );

        var children = statement.Execute(query);

        statement.Complete(children);

        return children;
    }

    private static async ValueTask<IList<TChild>> ReadStagedAsync<TChild>(
        QueryCommand query,
        EntityRows<TChild> rows,
        CancellationToken cancellationToken
    )
        where TChild : class
    {
        var statement = new StagedRows<IList<TChild>, EntityList<TChild>>(
            new EntityList<TChild>(rows.Staged(true)),
            CommandBehavior.Default
        );

        var children = await statement.ExecuteAsync(query, cancellationToken).ConfigureAwait(false);

        statement.Complete(children);

        return children;
    }

    /// <summary>A collection of loaded children never holds one the session deleted (ADR-0009, Decision 3).</summary>
    private List<TChild> WithoutRemoved<TChild>(IList<TChild> children)
        where TChild : class
    {
        var tracker = _trackers.For<TChild>();
        var kept = new List<TChild>(children.Count);

        foreach (var child in children)
        {
            if (tracker.StandingOf(child) != EntityStanding.Removed)
            {
                kept.Add(child);
            }
        }

        return kept;
    }

    /// <summary>
    /// Returns every entry the flush wrote to pending and, inside the user's transaction, makes it
    /// rollback-only: some of its writes may have reached the database.
    /// </summary>
    private void FailFlush()
    {
        _trackers.RejectWrites();
        _transaction?.MarkRollbackOnly();
    }

    private void Discard() => _discarded = true;

    private void ThrowIfUnusable()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_discarded)
        {
            throw new InvalidOperationException(
                "The session must be discarded: after a rollback, or a commit or rollback that failed, its tracked entities may no longer match the database. Dispose it and open a new session."
            );
        }
    }
}
