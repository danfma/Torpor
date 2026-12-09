using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Mapping;
using Torpor.Sessions.Collections;

namespace Torpor.Tests.Sessions;

/// <summary>The state a persistent bag keeps when another session's bag is handed to the session that adds its owner (ADR-0009, Decision 3).</summary>
public sealed class PersistentBagTests
{
    private sealed class Owner;

    private sealed class Member;

    /// <summary>A loader of a session that never loads: the bags of the test hold their members.</summary>
    private sealed class IdleLoader(Cascade cascade)
        : CollectionLoader<Member>(typeof(Owner), "_members", cascade, optimisticLock: true)
    {
        internal override bool IsLoadedBy(object session) => false;

        internal override void ThrowIfDisconnected(object owner) { }

        internal override List<Member> Load(object owner) =>
            throw new InvalidOperationException("The bag holds its members.");

        internal override ValueTask<List<Member>> LoadAsync(
            object owner,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("The bag holds its members.");
    }

    [Test]
    public async Task TheBagOfAnotherSessionIsModifiedAndLosesItsSnapshotWhenTheOwnerIsAdded()
    {
        var owner = new Owner();
        var member = new Member();
        var other = new IdleLoader(Cascade.DeleteOrphans);
        var added = new IdleLoader(Cascade.DeleteOrphans);
        var bag = new PersistentBag<Member>(
            owner,
            other,
            new List<Member> { member },
            modified: false
        );

        ((IPersistentCollection)bag).Accepted();

        IList<Member> field = bag;
        var adopted = PersistentBag<Member>.AdoptAdded(ref field, owner, added);

        await Assert.That(bag.Snapshot().Length).IsEqualTo(1);
        await Assert.That(adopted).IsNotSameReferenceAs(bag);
        await Assert.That(adopted.Modified).IsTrue();
        await Assert.That(adopted.Snapshot().IsEmpty).IsTrue();
        await Assert.That(adopted.Members).Contains(member);
    }
}
