using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Queries;

namespace Torpor.Testing.Sessions;

/// <summary>Runs one native query result method through the sync or the async API, so each scenario covers both.</summary>
public static class QueryCalls
{
    public static async ValueTask<T?> UniqueResult<T>(
        this ISQLQuery query,
        SessionApi api,
        CancellationToken cancellationToken = default
    ) =>
        api == SessionApi.Sync
            ? query.UniqueResult<T>()
            : await query.UniqueResultAsync<T>(cancellationToken);

    public static async ValueTask<IList<T?>> List<T>(
        this ISQLQuery query,
        SessionApi api,
        CancellationToken cancellationToken = default
    ) => api == SessionApi.Sync ? query.List<T>() : await query.ListAsync<T>(cancellationToken);

    public static async ValueTask<TResult?> UniqueResult<TResult>(
        this ISQLQuery<TResult> query,
        SessionApi api,
        CancellationToken cancellationToken = default
    )
        where TResult : class =>
        api == SessionApi.Sync
            ? query.UniqueResult()
            : await query.UniqueResultAsync(cancellationToken);

    public static async ValueTask<IList<TResult>> List<TResult>(
        this ISQLQuery<TResult> query,
        SessionApi api,
        CancellationToken cancellationToken = default
    )
        where TResult : class =>
        api == SessionApi.Sync ? query.List() : await query.ListAsync(cancellationToken);

    public static async ValueTask<int> ExecuteUpdate(
        this ISQLQuery query,
        SessionApi api,
        CancellationToken cancellationToken = default
    ) =>
        api == SessionApi.Sync
            ? query.ExecuteUpdate()
            : await query.ExecuteUpdateAsync(cancellationToken);
}
