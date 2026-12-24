using System.Runtime.CompilerServices;

namespace Torpor.Sessions.Collections;

/// <summary>
/// The bags of one element collection edge that know the rows of each owner (ADR-0036, Decision 2):
/// those that loaded them or wrote them. A list that lost its place in the owner's field still knows
/// them, so it is told when they change and giving it back replaces them. The bags of an owner are
/// chained through the bags, and held weakly by the owner, so a clean flush never comes here.
/// </summary>
/// <typeparam name="TElement">The element type.</typeparam>
internal sealed class ElementBagSnapshots<TElement>
{
    private readonly ConditionalWeakTable<object, PersistentElementBag<TElement>> _known = new();

    /// <summary>Records a bag that read the rows of its owner.</summary>
    public void Remember(PersistentElementBag<TElement> bag)
    {
        if (!_known.TryGetValue(bag.Owner, out var first))
        {
            _known.Add(bag.Owner, bag);

            return;
        }

        // A bag unloaded by a promotion (ADR-0032) is still chained when it loads again.
        for (var known = first; known is not null; known = known.NextKnown)
        {
            if (ReferenceEquals(known, bag))
            {
                return;
            }
        }

        bag.NextKnown = first.NextKnown;
        first.NextKnown = bag;
    }

    /// <summary>
    /// Records an accepted write of a bag: what every other bag of its owner knew is no longer what
    /// the database holds, and the written one is the only one left that knows it.
    /// </summary>
    public void Written(PersistentElementBag<TElement> bag)
    {
        if (!_known.TryGetValue(bag.Owner, out var first))
        {
            _known.Add(bag.Owner, bag);

            return;
        }

        var known = first;

        while (known is not null)
        {
            var next = known.NextKnown;

            known.NextKnown = null;

            if (!ReferenceEquals(known, bag))
            {
                known.Supersede();
            }

            known = next;
        }

        if (!ReferenceEquals(first, bag))
        {
            _known.AddOrUpdate(bag.Owner, bag);
        }
    }

    /// <summary>
    /// Detaches every bag of an owner the session no longer tracks, deleted or evicted, as the one in
    /// its field is: given to the owner again, it is adopted as a list of a new owner.
    /// </summary>
    public void OwnerGone(object owner)
    {
        if (!_known.TryGetValue(owner, out var known))
        {
            return;
        }

        _known.Remove(owner);

        while (known is not null)
        {
            var next = known.NextKnown;

            known.NextKnown = null;
            known.Detach();
            known = next;
        }
    }
}
