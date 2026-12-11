using System.Collections.Generic;
using System.Threading.Tasks;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Testing.Sessions;

namespace Torpor.Tests.Sessions.ReadOnly;

/// <summary>Runs a criteria query through the sync or the async API, so each test covers both.</summary>
internal static class CriteriaCalls
{
    public static async ValueTask<IList<TEntity>> List<TEntity>(
        this ICriteria<TEntity> criteria,
        SessionApi api
    )
        where TEntity : class =>
        api == SessionApi.Sync ? criteria.List() : await criteria.ListAsync();

    public static async ValueTask<TEntity?> UniqueResult<TEntity>(
        this ICriteria<TEntity> criteria,
        SessionApi api
    )
        where TEntity : class =>
        api == SessionApi.Sync ? criteria.UniqueResult() : await criteria.UniqueResultAsync();

    public static async ValueTask<long> Count<TEntity>(
        this ICriteria<TEntity> criteria,
        SessionApi api
    )
        where TEntity : class =>
        api == SessionApi.Sync ? criteria.Count() : await criteria.CountAsync();
}
