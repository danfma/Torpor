using System;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>Which flavour of the session API a scenario runs through.</summary>
public enum SessionApi
{
    Sync,
    Async,
}

/// <summary>Runs one session operation through the sync or the async API, so each scenario covers both.</summary>
internal static class SessionCalls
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
