using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Connections;
using Torpor.Sessions.Loading;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Tracking;
using Torpor.Sessions.Transactions;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// Reads the children of an eagerly fetched collection untracked for
/// <see cref="CollectionFetch{TChild}"/> (ADR-0033, Decision 5), sharing query preparation and array
/// error translation with <see cref="CollectionChildrenReader"/> via
/// <see cref="CollectionBatchQuery"/>.
/// </summary>
internal sealed class StatelessCollectionSource(
    SessionConnection connection,
    IUserTransactionSource transactions,
    StatelessReaders readers,
    IParameterBinder binder
) : ICollectionFetchSource
{
    public List<TChild>[] FetchChildren<TChild>(
        CollectionBatchRequest request,
        CallStaging? staging,
        ReadMode mode
    )
        where TChild : class
    {
        var reader = readers.For<TChild>();

        return CollectionBatchQuery.Fetch<
            TChild,
            UntrackedOrderedRows<TChild>,
            CollectionBatchQuery.GuardedPrepare,
            UntrackedTenant<TChild>
        >(
            connection,
            transactions,
            binder,
            request,
            new UntrackedTenant<TChild>(reader),
            new UntrackedOrderedRows<TChild>(reader)
        );
    }

    public ValueTask<List<TChild>[]> FetchChildrenAsync<TChild>(
        CollectionBatchRequest request,
        CallStaging? staging,
        ReadMode mode,
        CancellationToken cancellationToken
    )
        where TChild : class
    {
        var reader = readers.For<TChild>();

        return CollectionBatchQuery.FetchAsync<
            TChild,
            UntrackedOrderedRows<TChild>,
            CollectionBatchQuery.GuardedPrepare,
            UntrackedTenant<TChild>
        >(
            connection,
            transactions,
            binder,
            request,
            new UntrackedTenant<TChild>(reader),
            new UntrackedOrderedRows<TChild>(reader),
            cancellationToken
        );
    }

    private readonly struct UntrackedTenant<TChild>(UntrackedEntities<TChild> reader)
        : CollectionBatchQuery.ITenantBinding
        where TChild : class
    {
        public void Bind(ParameterSink sink) => reader.BindTenant(sink);
    }
}
