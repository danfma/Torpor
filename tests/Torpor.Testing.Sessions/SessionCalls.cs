using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Associations;

namespace Torpor.Testing.Sessions;

/// <summary>Runs one session operation through the sync or the async API, so each scenario covers both.</summary>
public static class SessionCalls
{
    public static async ValueTask<TEntity?> Get<TEntity, TId>(
        this ISession session,
        SessionApi api,
        TId id,
        CancellationToken cancellationToken = default
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId> =>
        api == SessionApi.Sync
            ? session.Get<TEntity, TId>(id)
            : await session.GetAsync<TEntity, TId>(id, cancellationToken);

    public static async ValueTask<TEntity?> Get<TEntity, TId>(
        this ISession session,
        SessionApi api,
        TId id,
        Association<TEntity> fetch,
        CancellationToken cancellationToken = default
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId> =>
        api == SessionApi.Sync
            ? session.Get(id, fetch)
            : await session.GetAsync(id, fetch, cancellationToken);

    public static async ValueTask<TEntity?> Get<TEntity, TId>(
        this ISession session,
        SessionApi api,
        TId id,
        LockMode lockMode,
        CancellationToken cancellationToken = default
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId> =>
        api == SessionApi.Sync
            ? session.Get<TEntity, TId>(id, lockMode)
            : await session.GetAsync<TEntity, TId>(id, lockMode, cancellationToken);

    public static async ValueTask Lock<TEntity>(
        this ISession session,
        SessionApi api,
        TEntity entity,
        LockMode lockMode,
        CancellationToken cancellationToken = default
    )
        where TEntity : class
    {
        if (api == SessionApi.Sync)
        {
            session.Lock(entity, lockMode);

            return;
        }

        await session.LockAsync(entity, lockMode, cancellationToken);
    }

    public static async ValueTask Initialize<TElement>(
        this ISession session,
        SessionApi api,
        IEnumerable<TElement> collection,
        CancellationToken cancellationToken = default
    )
        where TElement : class
    {
        if (api == SessionApi.Sync)
        {
            session.Initialize(collection);

            return;
        }

        await session.InitializeAsync(collection, cancellationToken);
    }

    public static async ValueTask Initialize<TEntity>(
        this ISession session,
        SessionApi api,
        TEntity owner,
        Association<TEntity> association,
        CancellationToken cancellationToken = default
    )
        where TEntity : class
    {
        if (api == SessionApi.Sync)
        {
            session.Initialize(owner, association);

            return;
        }

        await session.InitializeAsync(owner, association, cancellationToken);
    }

    public static async ValueTask Initialize<TEntity>(
        this ISession session,
        SessionApi api,
        IEnumerable<TEntity> owners,
        Association<TEntity> association,
        CancellationToken cancellationToken = default
    )
        where TEntity : class
    {
        if (api == SessionApi.Sync)
        {
            session.Initialize(owners, association);

            return;
        }

        await session.InitializeAsync(owners, association, cancellationToken);
    }

    public static async ValueTask Flush(
        this ISession session,
        SessionApi api,
        CancellationToken cancellationToken = default
    )
    {
        if (api == SessionApi.Sync)
        {
            session.Flush();

            return;
        }

        await session.FlushAsync(cancellationToken);
    }

    public static async ValueTask<ISessionTransaction> Begin(
        this ISession session,
        SessionApi api,
        CancellationToken cancellationToken = default
    ) =>
        api == SessionApi.Sync
            ? session.BeginTransaction()
            : await session.BeginTransactionAsync(cancellationToken);

    public static async ValueTask Commit(this ISessionTransaction transaction, SessionApi api)
    {
        if (api == SessionApi.Sync)
        {
            transaction.Commit();

            return;
        }

        await transaction.CommitAsync();
    }

    public static async ValueTask Rollback(this ISessionTransaction transaction, SessionApi api)
    {
        if (api == SessionApi.Sync)
        {
            transaction.Rollback();

            return;
        }

        await transaction.RollbackAsync();
    }

    public static async ValueTask Close(this IAsyncDisposable disposable, SessionApi api)
    {
        if (api == SessionApi.Sync)
        {
            ((IDisposable)disposable).Dispose();

            return;
        }

        await disposable.DisposeAsync();
    }
}
