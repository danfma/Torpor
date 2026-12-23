using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions.Tracking;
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

    [Test]
    public async Task FlushOrderWalksTheJoinKindsOnlyForASetThatHasThem()
    {
        var elements = WriteKindSet.EntityRows | WriteKindSet.ElementRows;

        var without = FlushOrder.WalkOf(elements);
        var with = FlushOrder.WalkOf(elements | WriteKindSet.JoinRows);

        await Assert
            .That(with.Except(without))
            .IsEquivalentTo(
                [WriteKind.JoinDeleteByOwner, WriteKind.JoinDelete, WriteKind.JoinInsert],
                CollectionOrdering.Matching
            );

        await Assert
            .That(FlushOrder.WalkOf(WriteKindSet.EntityRows | WriteKindSet.JoinRows))
            .DoesNotContain(WriteKind.ElementInsert);
    }

    [Test]
    public async Task FlushOrderPlacesJoinAndElementRowsBetweenUpdateAndDelete()
    {
        var all = WriteKindSet.EntityRows | WriteKindSet.ElementRows | WriteKindSet.JoinRows;

        await Assert
            .That(FlushOrder.WalkOf(all))
            .IsEquivalentTo(
                [
                    WriteKind.VersionOnly,
                    WriteKind.Insert,
                    WriteKind.Update,
                    WriteKind.JoinDeleteByOwner,
                    WriteKind.JoinDelete,
                    WriteKind.JoinInsert,
                    WriteKind.ElementDelete,
                    WriteKind.ElementInsert,
                    WriteKind.Delete,
                ],
                CollectionOrdering.Matching
            );

        await Assert
            .That(FlushOrder.KindAt(FlushOrder.StepAfterGuards))
            .IsEqualTo(WriteKind.Insert);
    }
}
