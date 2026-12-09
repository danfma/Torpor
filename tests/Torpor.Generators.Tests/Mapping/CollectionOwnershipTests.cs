using System.Threading.Tasks;
using Torpor.Generators.Mapping;
using RuntimeCascade = global::Torpor.Mapping.Cascade;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// Which cascades make a collection the owner of its children, in the runtime's own flags: the
/// generator reads a cascade as an integer and must mean what <c>Torpor.Mapping.Cascade</c> means.
/// </summary>
public sealed class CollectionOwnershipTests
{
    [Test]
    [Arguments(RuntimeCascade.All | RuntimeCascade.DeleteOrphans, true)]
    [Arguments(RuntimeCascade.All, false)]
    [Arguments(RuntimeCascade.DeleteOrphans, false)]
    [Arguments(RuntimeCascade.Persist | RuntimeCascade.DeleteOrphans, false)]
    [Arguments(RuntimeCascade.Remove | RuntimeCascade.DeleteOrphans, false)]
    [Arguments(RuntimeCascade.None, false)]
    public async Task ACollectionOwnsItsChildrenWhenItSavesDeletesAndOrphanDeletesThem(
        RuntimeCascade cascade,
        bool owns
    )
    {
        await Assert.That(CollectionOf(cascade).OwnsItsChildren).IsEqualTo(owns);
    }

    private static CollectionMap CollectionOf(RuntimeCascade cascade) =>
        new(
            0,
            "Lines",
            "_lines",
            "global::Shop.OrderLine",
            "Shop.OrderLine",
            "Shop.OrderLine",
            "_order",
            (int)cascade,
            null
        );
}
