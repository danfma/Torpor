using System;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Locking;
using Torpor.Sessions.Queries;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// Direct untracked reads by identifier (<c>Get</c> and <c>Refresh</c>) for
/// <see cref="StatelessSession"/> (ADR-0033, Decisions 1 and 5): validates the session guard, row
/// lock, and user transaction, prepares commands with tenant ownership filtering, and hydrates or
/// overwrites without tracking.
/// </summary>
internal readonly struct StatelessRowReader(
    IQueryOrigin origin,
    StatelessReaders readers,
    IParameterBinder binder
)
{
    public TEntity? Get<TEntity, TId>(TId id)
        where TEntity : class
        where TId : notnull, IEquatable<TId> => ReadById<TEntity, TId>(id, rowLock: null);

    public ValueTask<TEntity?> GetAsync<TEntity, TId>(TId id, CancellationToken cancellationToken)
        where TEntity : class
        where TId : notnull, IEquatable<TId> =>
        ReadByIdAsync<TEntity, TId>(id, rowLock: null, cancellationToken);

    public TEntity? Get<TEntity, TId>(TId id, LockMode lockMode)
        where TEntity : class
        where TId : notnull, IEquatable<TId> => ReadById<TEntity, TId>(id, RowLockOf(lockMode));

    public ValueTask<TEntity?> GetAsync<TEntity, TId>(
        TId id,
        LockMode lockMode,
        CancellationToken cancellationToken
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId> =>
        ReadByIdAsync<TEntity, TId>(id, RowLockOf(lockMode), cancellationToken);

    public void Refresh<TEntity>(TEntity entity)
        where TEntity : class => RefreshEntity(entity, rowLock: null);

    public ValueTask RefreshAsync<TEntity>(TEntity entity, CancellationToken cancellationToken)
        where TEntity : class => RefreshEntityAsync(entity, rowLock: null, cancellationToken);

    public void Refresh<TEntity>(TEntity entity, LockMode lockMode)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(entity);

        RefreshEntity(entity, RowLockOf(lockMode));
    }

    public ValueTask RefreshAsync<TEntity>(
        TEntity entity,
        LockMode lockMode,
        CancellationToken cancellationToken
    )
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(entity);

        return RefreshEntityAsync(entity, RowLockOf(lockMode), cancellationToken);
    }

    private TEntity? ReadById<TEntity, TId>(TId id, SqlRowLock? rowLock)
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        var reader = PrepareRead<TEntity, TId>(rowLock);
        var command = SelectByIdCommand(reader, id, rowLock);

        return new QueryCommand(origin.Connection, command, origin.Transactions).Read<
            TEntity?,
            UntrackedById<TEntity>
        >(new UntrackedById<TEntity>(reader), CommandBehavior.SingleRow);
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

            return new QueryCommand(origin.Connection, command, origin.Transactions).ReadAsync<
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
        origin.ThrowIfUnusable();

        var reader = readers.For<TEntity, TId>();

        origin.Connection.Guard.ThrowIfReading();

        if (rowLock is not null)
        {
            new LockTransactionRule(origin.Transactions).RequireTransaction();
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
        origin.Connection.Guard.Enter();

        try
        {
            return origin.Connection.CreatePrepared(
                (reader, id, rowLock, binder),
                static (command, state) =>
                    state.reader.PrepareSelectById(state.id, state.rowLock, command, state.binder)
            );
        }
        finally
        {
            origin.Connection.Guard.Exit();
        }
    }

    private void RefreshEntity<TEntity>(TEntity entity, SqlRowLock? rowLock)
        where TEntity : class
    {
        var reader = PrepareRefresh(entity, rowLock);
        var command = SelectForRefreshCommand(reader, entity, rowLock);

        var found = new QueryCommand(origin.Connection, command, origin.Transactions).Read<
            bool,
            RefreshById<TEntity>
        >(new RefreshById<TEntity>(reader, entity), CommandBehavior.SingleRow);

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

        var found = await new QueryCommand(origin.Connection, command, origin.Transactions)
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
        origin.ThrowIfUnusable();
        ArgumentNullException.ThrowIfNull(entity);

        var reader = readers.For<TEntity>();

        origin.Connection.Guard.ThrowIfReading();

        if (rowLock is not null)
        {
            new LockTransactionRule(origin.Transactions).RequireTransaction();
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
        origin.Connection.Guard.Enter();

        try
        {
            return origin.Connection.CreatePrepared(
                (reader, entity, rowLock, binder),
                static (command, state) =>
                    state.reader.PrepareRefresh(state.entity, state.rowLock, command, state.binder)
            );
        }
        finally
        {
            origin.Connection.Guard.Exit();
        }
    }

    private static SqlRowLock? RowLockOf(LockMode lockMode) =>
        lockMode == LockMode.Force ? throw ForceNotSupported() : lockMode.RowLock();

    private static InvalidOperationException ForceNotSupported() =>
        new(
            "LockMode.Force increments the version of an entity a session tracks; a stateless session tracks none. Update the entity instead."
        );
}
