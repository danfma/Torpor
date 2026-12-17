using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Loading;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Tracking;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// Reads the children of an eagerly fetched collection untracked for
/// <see cref="CollectionFetch{TChild}"/> (ADR-0033, Decision 5), sharing query preparation and array
/// error translation with <see cref="CollectionChildrenReader"/> via
/// <see cref="CollectionBatchQuery"/>.
/// </summary>
internal sealed class StatelessCollectionSource(
    IQueryOrigin origin,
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

        return CollectionBatchQuery.Fetch<TChild, UntrackedOrderedRows<TChild>>(
            origin,
            binder,
            request,
            reader,
            new UntrackedOrderedRows<TChild>(reader),
            guard: true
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

        return CollectionBatchQuery.FetchAsync<TChild, UntrackedOrderedRows<TChild>>(
            origin,
            binder,
            request,
            reader,
            new UntrackedOrderedRows<TChild>(reader),
            cancellationToken,
            guard: true
        );
    }
}
