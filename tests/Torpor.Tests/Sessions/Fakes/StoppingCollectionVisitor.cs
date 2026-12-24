using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Torpor.Sessions;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Tracking;
using Torpor.Testing.Publishing.Tenancy;

namespace Torpor.Tests.Sessions.Fakes;

internal sealed class StoppingCollectionVisitor(bool stopsAfterFirst = true) : ICollectionVisitor
{
    public int Owners { get; private set; }

    public bool IsComplete => stopsAfterFirst && Owners != 0;

    public void Inspect(ISession session) =>
        Trackers((Session)session).For<NonPersistingBasket, int>().CascadeCollections(this);

    public void Visit<TChild, TOwnerId>(
        in CollectionCascade visit,
        int index,
        ref IList<TChild> field,
        TOwnerId ownerId,
        Func<TChild, BackReference<TOwnerId>>? backReference
    )
        where TChild : class
        where TOwnerId : notnull, IEquatable<TOwnerId> => Owners++;

    public void VisitElement<TElement, TOwnerId>(
        in CollectionCascade visit,
        int index,
        ref IList<TElement> field,
        TOwnerId ownerId
    )
        where TOwnerId : notnull, IEquatable<TOwnerId> => Owners++;

    public static void AddNewOwner(ISession session) => session.Add(NewOwner());

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern NonPersistingBasket NewOwner();

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_trackers")]
    private static extern ref EntityTrackers Trackers(Session session);

    public void VisitManyToMany<TTarget>(
        in CollectionCascade visit,
        int index,
        ref IList<TTarget> field
    )
        where TTarget : class { }
}
