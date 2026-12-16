using System.Threading.Tasks;
using Torpor.Sessions.Tracking;

namespace Torpor.Tests.Sessions.ReadOnly;

/// <summary>
/// The states a <see cref="ReadMode"/> can be in (ADR-0032, Decisions 3 and 5): every one has a
/// name, so no caller relies on <c>default</c> to mean "writable, promotes nothing".
/// </summary>
public sealed class ReadModeTests
{
    [Test]
    public async Task NoPromotionTracksWritableAndPromotesNothing()
    {
        var mode = ReadMode.NoPromotion;

        await Assert.That(mode.Tracking).IsEqualTo(EntityTracking.Writable);
        await Assert.That(mode.Promotes).IsFalse();
    }

    [Test]
    public async Task NoPromotionIsTheModeOfAWritableImplicitRead()
    {
        await Assert.That(ReadMode.NoPromotion).IsEqualTo(ReadMode.Implicit(false));
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task AnExplicitReadPromotesExactlyWhenItIsWritable(bool readOnly)
    {
        var mode = ReadMode.Explicit(readOnly);

        await Assert.That(mode.Promotes).IsEqualTo(!readOnly);
        await Assert
            .That(mode.Tracking)
            .IsEqualTo(readOnly ? EntityTracking.ReadOnly : EntityTracking.Writable);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task AnImplicitReadNeverPromotes(bool readOnly)
    {
        var mode = ReadMode.Implicit(readOnly);

        await Assert.That(mode.Promotes).IsFalse();
        await Assert
            .That(mode.Tracking)
            .IsEqualTo(readOnly ? EntityTracking.ReadOnly : EntityTracking.Writable);
    }
}
