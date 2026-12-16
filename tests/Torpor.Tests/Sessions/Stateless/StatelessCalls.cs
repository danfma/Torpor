using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Testing.Sessions;

namespace Torpor.Tests.Sessions.Stateless;

/// <summary>Runs one stateless operation through the sync or the async API, so each test covers both.</summary>
internal static class StatelessCalls
{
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

    public static async ValueTask Commit(this ISessionTransaction transaction, SessionApi api)
    {
        if (api == SessionApi.Sync)
        {
            transaction.Commit();
        }
        else
        {
            await transaction.CommitAsync();
        }
    }

    public static async ValueTask Rollback(this ISessionTransaction transaction, SessionApi api)
    {
        if (api == SessionApi.Sync)
        {
            transaction.Rollback();
        }
        else
        {
            await transaction.RollbackAsync();
        }
    }
}
