using System;
using System.Collections.Generic;
using Torpor.Sessions.Collections;

namespace Torpor.Tests.Sessions.Fakes;

internal sealed class StoppingCollectionVisitor : ICollectionVisitor
{
    public int Owners { get; private set; }

    public bool IsComplete => Owners != 0;

    public bool Visits(CascadeMode mode) => true;

    public void BeforeOwner(ICollectionOwnership ownership, int count) => Owners++;

    public void Visit<TChild, TOwnerId>(
        in CollectionCascade visit,
        int index,
        ref IList<TChild> field,
        TOwnerId ownerId,
        Func<TChild, BackReference<TOwnerId>>? backReference
    )
        where TChild : class
        where TOwnerId : notnull, IEquatable<TOwnerId> =>
        throw new InvalidOperationException("The fixture entity has no collections.");
}
