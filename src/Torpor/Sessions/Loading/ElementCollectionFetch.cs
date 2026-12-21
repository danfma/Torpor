using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Loading;

/// <summary>
/// Eager fetch of an element collection edge (ADR-0036): deduplicates owner instances by key before
/// collecting array parameters so stateless queries returning duplicate owner rows never fail
/// <see cref="KeyCollector"/>, and gives each duplicate instance its own list copy.
/// </summary>
internal sealed class ElementCollectionFetch<TElement>(
    IElementCollectionFetchSource source,
    ElementCollectionLoader<TElement> loader,
    ElementCollectionEdge edge,
    FetchSelects selects,
    ITenantBinder ownerTenant
) : FetchedAssociation
{
    private readonly List<object> _owners = [];
    private readonly List<object> _uniqueOwners = [];
    private readonly List<int> _ownerSlots = [];

    private List<TElement>[] _elements = [];

    public override void Execute(IReadOnlyList<object> parents, CallStaging? staging)
    {
        if (SelectOwners(parents))
        {
            _elements = source.FetchElements<TElement>(Request(), edge, ownerTenant);
        }
    }

    public override async ValueTask ExecuteAsync(
        IReadOnlyList<object> parents,
        CallStaging? staging,
        CancellationToken cancellationToken
    )
    {
        if (SelectOwners(parents))
        {
            _elements = await source
                .FetchElementsAsync<TElement>(Request(), edge, ownerTenant, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    public override void Fill()
    {
        var claimed = _uniqueOwners.Count > 0 ? new bool[_uniqueOwners.Count] : [];

        for (var i = 0; i < _owners.Count; i++)
        {
            var slot = _ownerSlots[i];
            var rows = claimed[slot] ? new List<TElement>(_elements[slot]) : _elements[slot];

            claimed[slot] = true;
            BagOf(_owners[i]).FillLoaded(rows);
        }

        _elements = [];
    }

    private bool SelectOwners(IReadOnlyList<object> parents)
    {
        _owners.Clear();
        _uniqueOwners.Clear();
        _ownerSlots.Clear();

        if (parents.Count == 0)
        {
            return false;
        }

        if (parents.Count == 1)
        {
            if (IsEligible(parents[0]))
            {
                _owners.Add(parents[0]);
                _uniqueOwners.Add(parents[0]);
                _ownerSlots.Add(0);
            }

            return _uniqueOwners.Count > 0;
        }

        var slotsByKey = new Dictionary<object, int>();

        foreach (var parent in parents)
        {
            if (!IsEligible(parent))
            {
                continue;
            }

            var key = selects.OwnerKey.Identify(parent);

            if (!slotsByKey.TryGetValue(key, out var slot))
            {
                slot = _uniqueOwners.Count;
                slotsByKey[key] = slot;
                _uniqueOwners.Add(parent);
            }

            _owners.Add(parent);
            _ownerSlots.Add(slot);
        }

        return _uniqueOwners.Count > 0;
    }

    private bool IsEligible(object parent) =>
        edge.ReadField(parent) is PersistentElementBag<TElement> { IsInitialized: false } bag
        && ReferenceEquals(bag.Loader, loader)
        && ReferenceEquals(bag.Owner, parent);

    private CollectionBatchRequest Request() =>
        new(
            selects.Array,
            selects.ForeignKey,
            selects.OwnerKey,
            _uniqueOwners[0],
            _uniqueOwners.Count == 1 ? [] : _uniqueOwners.GetRange(1, _uniqueOwners.Count - 1),
            selects.Single,
            loader.AllowDatabaseTypes
        );

    private PersistentElementBag<TElement> BagOf(object owner) =>
        (PersistentElementBag<TElement>)edge.ReadField(owner)!;
}
