using System.Collections.Generic;
using System.Threading.Tasks;
using Torpor.Mapping;
using Torpor.Sessions.Collections;

namespace Torpor.Tests.Sessions;

/// <summary>
/// The one predicate of ADR-0024 for "this collection's membership changed" (ADR-0025): a loaded
/// owner's modified bag, a plain list that replaced it, never an unchanged bag, a new or removed owner,
/// or a collection that opted out. The write pass records the owner with it and the inspection answers
/// <c>IsDirty</c> with it.
/// </summary>
public sealed class OwnerVersionChangeTests
{
    [Test]
    public async Task AReplacedPlainListOfALoadedOwnerIsDue()
    {
        var loader = Loader(optimisticLock: true);
        IList<object> replaced = new List<object>();

        await Assert.That(OwnerVersionChange.IsDue(CascadeMode.Loaded, loader, replaced)).IsTrue();
    }

    [Test]
    public async Task AModifiedBagIsDueAndAnUnmodifiedOneIsNot()
    {
        var loader = Loader(optimisticLock: true);
        var owner = new object();
        IList<object> field = new List<object>();

        var bag = PersistentBag<object>.Adopt(ref field, owner, loader);

        await Assert.That(OwnerVersionChange.IsDue(CascadeMode.Loaded, loader, bag)).IsTrue();

        ((IPersistentCollection)bag).Accepted();

        await Assert.That(OwnerVersionChange.IsDue(CascadeMode.Loaded, loader, bag)).IsFalse();
    }

    [Test]
    public async Task OnlyALoadedOwnerIsDue()
    {
        IList<object> replaced = new List<object>();
        var loader = Loader(optimisticLock: true);

        await Assert.That(OwnerVersionChange.IsDue(CascadeMode.Added, loader, replaced)).IsFalse();
        await Assert
            .That(OwnerVersionChange.IsDue(CascadeMode.Removed, loader, replaced))
            .IsFalse();
        await Assert
            .That(OwnerVersionChange.IsDue(CascadeMode.Forgotten, loader, replaced))
            .IsFalse();
    }

    [Test]
    public async Task ACollectionThatOptedOutIsNeverDue()
    {
        IList<object> replaced = new List<object>();

        await Assert
            .That(
                OwnerVersionChange.IsDue(
                    CascadeMode.Loaded,
                    Loader(optimisticLock: false),
                    replaced
                )
            )
            .IsFalse();
    }

    private static TestLoader Loader(bool optimisticLock) => new(optimisticLock);

    private sealed class TestLoader(bool optimisticLock)
        : CollectionLoader<object>(typeof(object), "members", Cascade.All, optimisticLock)
    {
        internal override bool IsLoadedBy(object session) => false;

        internal override void ThrowIfDisconnected(object owner) { }

        internal override List<object> Load(object owner) => [];

        internal override System.Threading.Tasks.ValueTask<List<object>> LoadAsync(
            object owner,
            System.Threading.CancellationToken cancellationToken
        ) => new([]);
    }
}
