using System;
using System.Data;
using System.Data.Common;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Diagnostics;
using Torpor.Sessions.Connections;
using Torpor.Sessions.Locking;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Sessions.Transactions;
using Torpor.Sessions.Writes;
using Torpor.Sql;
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
        IWriteTarget,
        IUserTransactionSource,
        IQueryOrigin,
        IEntityRowsSource,
        IRowReaderSource
{
    private readonly WriteExecutionFactory _writeExecutions;
    private readonly IParameterBinder _binder;
    private readonly CompiledCatalog _catalog;
    private readonly ISqlDialect _dialect;
    private readonly SessionConnection _connection;
    private readonly ImplicitTransaction _implicitTransaction;
    private readonly AutocommitOutcome _autocommit;
    private readonly StatelessWriteSources _writes;

    private StatelessReaders? _readers;
    private StatelessReferenceTargets? _targets;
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
        _catalog = catalog;
        _dialect = provider.Dialect;
        _connection = ownership.Connect(provider, observer);
        _implicitTransaction = new ImplicitTransaction(_connection, discard);
        _autocommit = new AutocommitOutcome(_connection, provider.FailureClassifier, discard);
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

    void IQueryOrigin.ThrowIfUnusable() => ThrowIfUnusable();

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

    private StatelessReaders Readers =>
        _readers ??= new StatelessReaders(_catalog, TenantIdentifier);

    private StatelessReferenceTargets Targets =>
        _targets ??= new StatelessReferenceTargets(this, Readers, _binder);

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

    public TEntity? Get<TEntity, TId>(TId id)
        where TEntity : class
        where TId : notnull, IEquatable<TId> => ReadById<TEntity, TId>(id, rowLock: null);

    public ValueTask<TEntity?> GetAsync<TEntity, TId>(
        TId id,
        CancellationToken cancellationToken = default
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId> =>
        ReadByIdAsync<TEntity, TId>(id, rowLock: null, cancellationToken);

    public TEntity? Get<TEntity, TId>(TId id, LockMode lockMode)
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        if (lockMode == LockMode.Force)
        {
            ThrowIfUnusable();

            throw ForceNotSupported();
        }

        var rowLock = lockMode.RowLock();

        return ReadById<TEntity, TId>(id, rowLock);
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

            throw ForceNotSupported();
        }

        var rowLock = lockMode.RowLock();

        return ReadByIdAsync<TEntity, TId>(id, rowLock, cancellationToken);
    }

    public void Refresh<TEntity>(TEntity entity)
        where TEntity : class => RefreshEntity(entity, rowLock: null);

    public ValueTask RefreshAsync<TEntity>(
        TEntity entity,
        CancellationToken cancellationToken = default
    )
        where TEntity : class => RefreshEntityAsync(entity, rowLock: null, cancellationToken);

    public void Refresh<TEntity>(TEntity entity, LockMode lockMode)
        where TEntity : class
    {
        if (lockMode == LockMode.Force)
        {
            ThrowIfUnusable();
            ArgumentNullException.ThrowIfNull(entity);

            throw ForceNotSupported();
        }

        var rowLock = lockMode.RowLock();

        RefreshEntity(entity, rowLock);
    }

    public ValueTask RefreshAsync<TEntity>(
        TEntity entity,
        LockMode lockMode,
        CancellationToken cancellationToken = default
    )
        where TEntity : class
    {
        if (lockMode == LockMode.Force)
        {
            ThrowIfUnusable();
            ArgumentNullException.ThrowIfNull(entity);

            throw ForceNotSupported();
        }

        var rowLock = lockMode.RowLock();

        return RefreshEntityAsync(entity, rowLock, cancellationToken);
    }

    public ICriteria<TEntity> Query<TEntity>()
        where TEntity : class
    {
        ThrowIfUnusable();

        var reader = Readers.For<TEntity>();

        return new StatelessCriteria<TEntity>(
            new(this, reader, _dialect, _binder, Targets, Readers, TenantIdentifier),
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

    private TEntity? ReadById<TEntity, TId>(TId id, SqlRowLock? rowLock)
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        var reader = PrepareRead<TEntity, TId>(rowLock);
        var command = SelectByIdCommand(reader, id, rowLock);

        return new QueryCommand(_connection, command, this).Read<TEntity?, UntrackedById<TEntity>>(
            new UntrackedById<TEntity>(reader),
            CommandBehavior.SingleRow
        );
    }

    private ValueTask<TEntity?> ReadByIdAsync<TEntity, TId>(
        TId id,
        SqlRowLock? rowLock,
        CancellationToken cancellationToken
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        var reader = PrepareRead<TEntity, TId>(rowLock);

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<TEntity?>(cancellationToken);
        }

        try
        {
            var command = SelectByIdCommand(reader, id, rowLock);

            return new QueryCommand(_connection, command, this).ReadAsync<
                TEntity?,
                UntrackedById<TEntity>
            >(new UntrackedById<TEntity>(reader), CommandBehavior.SingleRow, cancellationToken);
        }
        catch (Exception exception)
        {
            return ValueTask.FromException<TEntity?>(exception);
        }
    }

    private UntrackedEntities<TEntity, TId> PrepareRead<TEntity, TId>(SqlRowLock? rowLock)
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        ThrowIfUnusable();

        var reader = Readers.For<TEntity, TId>();

        _connection.Guard.ThrowIfReading();

        if (rowLock is not null)
        {
            new LockTransactionRule(this).RequireTransaction();
        }

        return reader;
    }

    private DbCommand SelectByIdCommand<TEntity, TId>(
        UntrackedEntities<TEntity, TId> reader,
        TId id,
        SqlRowLock? rowLock
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        _connection.Guard.Enter();

        try
        {
            return _connection.CreatePrepared(
                (reader, id, rowLock, binder: _binder),
                static (command, state) =>
                    state.reader.PrepareSelectById(state.id, state.rowLock, command, state.binder)
            );
        }
        finally
        {
            _connection.Guard.Exit();
        }
    }

    private void RefreshEntity<TEntity>(TEntity entity, SqlRowLock? rowLock)
        where TEntity : class
    {
        var reader = PrepareRefresh(entity, rowLock);
        var command = SelectForRefreshCommand(reader, entity, rowLock);
        var found = new QueryCommand(_connection, command, this).Read<bool, RefreshById<TEntity>>(
            new RefreshById<TEntity>(reader, entity),
            CommandBehavior.SingleRow
        );

        if (!found)
        {
            throw ObjectNotFoundException.CannotRefresh(
                typeof(TEntity),
                reader.IdentifierOf(entity)
            );
        }
    }

    private ValueTask RefreshEntityAsync<TEntity>(
        TEntity entity,
        SqlRowLock? rowLock,
        CancellationToken cancellationToken
    )
        where TEntity : class
    {
        var reader = PrepareRefresh(entity, rowLock);

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled(cancellationToken);
        }

        return SendRefreshAsync(reader, entity, rowLock, cancellationToken);
    }

    private async ValueTask SendRefreshAsync<TEntity>(
        UntrackedEntities<TEntity> reader,
        TEntity entity,
        SqlRowLock? rowLock,
        CancellationToken cancellationToken
    )
        where TEntity : class
    {
        var command = SelectForRefreshCommand(reader, entity, rowLock);
        var found = await new QueryCommand(_connection, command, this)
            .ReadAsync<bool, RefreshById<TEntity>>(
                new RefreshById<TEntity>(reader, entity),
                CommandBehavior.SingleRow,
                cancellationToken
            )
            .ConfigureAwait(false);

        if (!found)
        {
            throw ObjectNotFoundException.CannotRefresh(
                typeof(TEntity),
                reader.IdentifierOf(entity)
            );
        }
    }

    private UntrackedEntities<TEntity> PrepareRefresh<TEntity>(TEntity entity, SqlRowLock? rowLock)
        where TEntity : class
    {
        ThrowIfUnusable();
        ArgumentNullException.ThrowIfNull(entity);

        var reader = Readers.For<TEntity>();

        _connection.Guard.ThrowIfReading();

        if (rowLock is not null)
        {
            new LockTransactionRule(this).RequireTransaction();
        }

        return reader;
    }

    private DbCommand SelectForRefreshCommand<TEntity>(
        UntrackedEntities<TEntity> reader,
        TEntity entity,
        SqlRowLock? rowLock
    )
        where TEntity : class
    {
        _connection.Guard.Enter();

        try
        {
            return _connection.CreatePrepared(
                (reader, entity, rowLock, binder: _binder),
                static (command, state) =>
                    state.reader.PrepareRefresh(state.entity, state.rowLock, command, state.binder)
            );
        }
        finally
        {
            _connection.Guard.Exit();
        }
    }

    private static InvalidOperationException ForceNotSupported() =>
        new(
            "LockMode.Force increments the version of an entity a session tracks; a stateless session tracks none. Update the entity instead."
        );

    private void Write<TEntity>(WriteKind kind, TEntity entity)
        where TEntity : class
    {
        var source = SourceOf(entity);
        var first = source.Begin(kind, entity);

        _connection.Guard.Enter();

        // After the guard: a call it refuses must not erase what the running call already sent.
        _sent = false;

        var applied = false;

        try
        {
            var writes = new StatelessWriteCursor(source);

            _writeExecutions
                .For<StatelessWriteCursor>(ProfileOf(source))
                .Execute(this, ref writes, first);
            applied = true;
            Accept(source);
        }
        catch
        {
            Fail(source, applied);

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

            applied = true;
            Accept(source);
        }
        catch
        {
            Fail(source, applied);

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
    /// then could not be accepted leaves an outcome the session cannot use.
    /// </summary>
    private void Fail(StatelessWrites source, bool applied)
    {
        if (_lifecycle.Current is not null)
        {
            if (_sent)
            {
                _lifecycle.FailedInside();
            }

            return;
        }

        if (applied || source.OutcomeUnknown)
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
