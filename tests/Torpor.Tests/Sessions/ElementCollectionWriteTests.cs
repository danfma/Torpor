using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Torpor.Sessions.Writes;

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
    public async Task FlushOrderPlacesElementDeleteAndInsertBetweenUpdateAndDelete()
    {
        var order = new Torpor.Sessions.Tracking.FlushOrder();

        await Assert.That(Torpor.Sessions.Tracking.FlushOrder.KindCount).IsEqualTo(6);
        await Assert
            .That(Torpor.Sessions.Tracking.FlushOrder.KindAt(0))
            .IsEqualTo(WriteKind.VersionOnly);
        await Assert
            .That(Torpor.Sessions.Tracking.FlushOrder.KindAt(1))
            .IsEqualTo(WriteKind.Insert);
        await Assert
            .That(Torpor.Sessions.Tracking.FlushOrder.KindAt(2))
            .IsEqualTo(WriteKind.Update);
        await Assert
            .That(Torpor.Sessions.Tracking.FlushOrder.KindAt(3))
            .IsEqualTo(WriteKind.ElementDelete);
        await Assert
            .That(Torpor.Sessions.Tracking.FlushOrder.KindAt(4))
            .IsEqualTo(WriteKind.ElementInsert);
        await Assert
            .That(Torpor.Sessions.Tracking.FlushOrder.KindAt(5))
            .IsEqualTo(WriteKind.Delete);
        await Assert
            .That(
                Torpor.Sessions.Tracking.FlushOrder.KindAt(
                    Torpor.Sessions.Tracking.FlushOrder.StepAfterGuards
                )
            )
            .IsEqualTo(WriteKind.Insert);
        await Assert.That(order.Count).IsEqualTo(0);
    }
}
