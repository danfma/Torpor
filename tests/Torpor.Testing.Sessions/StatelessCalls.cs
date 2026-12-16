using System;
using System.Threading.Tasks;
using Torpor.Sessions;

namespace Torpor.Testing.Sessions;

/// <summary>Runs one stateless operation through the sync or the async API, so each test covers both.</summary>
public static class StatelessCalls
{
    public static async ValueTask<TEntity?> Get<TEntity, TId>(
        this IStatelessSession session,
        SessionApi api,
        TId id
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId> =>
        api == SessionApi.Sync
            ? session.Get<TEntity, TId>(id)
            : await session.GetAsync<TEntity, TId>(id);

    public static async ValueTask<TEntity?> Get<TEntity, TId>(
        this IStatelessSession session,
        SessionApi api,
        TId id,
        LockMode lockMode
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId> =>
        api == SessionApi.Sync
            ? session.Get<TEntity, TId>(id, lockMode)
            : await session.GetAsync<TEntity, TId>(id, lockMode);

    public static async ValueTask Refresh<TEntity>(
        this IStatelessSession session,
        SessionApi api,
        TEntity entity
    )
        where TEntity : class
    {
        if (api == SessionApi.Sync)
        {
            session.Refresh(entity);
        }
        else
        {
            await session.RefreshAsync(entity);
        }
    }

    public static async ValueTask Refresh<TEntity>(
        this IStatelessSession session,
        SessionApi api,
        TEntity entity,
        LockMode lockMode
    )
        where TEntity : class
    {
        if (api == SessionApi.Sync)
        {
            session.Refresh(entity, lockMode);
        }
        else
        {
            await session.RefreshAsync(entity, lockMode);
        }
    }

    public static async ValueTask Insert<TEntity>(
        this IStatelessSession session,
        SessionApi api,
        TEntity entity
    )
        where TEntity : class
    {
        if (api == SessionApi.Sync)
        {
            session.Insert(entity);
        }
        else
        {
            await session.InsertAsync(entity);
        }
    }

    public static async ValueTask Update<TEntity>(
        this IStatelessSession session,
        SessionApi api,
        TEntity entity
    )
        where TEntity : class
    {
        if (api == SessionApi.Sync)
        {
            session.Update(entity);
        }
        else
        {
            await session.UpdateAsync(entity);
        }
    }

    public static async ValueTask Delete<TEntity>(
        this IStatelessSession session,
        SessionApi api,
        TEntity entity
    )
        where TEntity : class
    {
        if (api == SessionApi.Sync)
        {
            session.Delete(entity);
        }
        else
        {
            await session.DeleteAsync(entity);
        }
    }

    public static async ValueTask<ISessionTransaction> Begin(
        this IStatelessSession session,
        SessionApi api
    ) =>
        api == SessionApi.Sync ? session.BeginTransaction() : await session.BeginTransactionAsync();
}
