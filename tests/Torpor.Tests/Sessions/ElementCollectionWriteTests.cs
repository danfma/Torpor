using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions.Writes;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions;

public sealed class ElementCollectionWriteTests
{
    [Test]
    public async Task WriteKindChecksRowsIsExhaustiveAndExcludesElementDelete()
    {
        await Assert.That(WriteKind.Insert.ChecksRows()).IsFalse();
        await Assert.That(WriteKind.ElementDelete.ChecksRows()).IsFalse();
        await Assert.That(WriteKind.Update.ChecksRows()).IsTrue();
        await Assert.That(WriteKind.Delete.ChecksRows()).IsTrue();
        await Assert.That(WriteKind.VersionOnly.ChecksRows()).IsTrue();
        await Assert.That(WriteKind.ElementInsert.ChecksRows()).IsTrue();
        await Assert.That(() => WriteKind.None.ChecksRows()).Throws<ArgumentOutOfRangeException>();
    }

    // A session without many-to-many walks no join kind, so its flush costs what it did (ADR-0035).
    [Test]
    public async Task FlushOrderWalksTheJoinKindsOnlyOnceThereAreJoins()
    {
        var order = new Torpor.Sessions.Tracking.FlushOrder();

        var before = Enumerable.Range(0, order.KindCount).Select(order.KindAt).ToList();

        order.EnsureJoins();

        var after = Enumerable.Range(0, order.KindCount).Select(order.KindAt).ToList();

        await Assert.That(before).DoesNotContain(WriteKind.JoinInsert);

        await Assert
            .That(after.Except(before))
            .IsEquivalentTo(
                [WriteKind.JoinDeleteByOwner, WriteKind.JoinDelete, WriteKind.JoinInsert],
                CollectionOrdering.Matching
            );
    }

    [Test]
    public async Task FlushOrderPlacesElementDeleteAndInsertBetweenUpdateAndDelete()
    {
        var order = new Torpor.Sessions.Tracking.FlushOrder();

        order.EnsureJoins();

        await Assert.That(order.KindCount).IsEqualTo(9);

        await Assert.That(order.KindAt(0)).IsEqualTo(WriteKind.VersionOnly);

        await Assert.That(order.KindAt(1)).IsEqualTo(WriteKind.Insert);

        await Assert.That(order.KindAt(2)).IsEqualTo(WriteKind.Update);

        await Assert.That(order.KindAt(6)).IsEqualTo(WriteKind.ElementDelete);

        await Assert.That(order.KindAt(7)).IsEqualTo(WriteKind.ElementInsert);

        await Assert.That(order.KindAt(8)).IsEqualTo(WriteKind.Delete);

        await Assert
            .That(order.KindAt(Torpor.Sessions.Tracking.FlushOrder.StepAfterGuards))
            .IsEqualTo(WriteKind.Insert);

        await Assert.That(order.Count).IsEqualTo(0);
    }
}
