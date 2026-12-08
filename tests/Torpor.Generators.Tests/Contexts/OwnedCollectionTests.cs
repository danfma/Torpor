using System.Threading.Tasks;
using Torpor.Generators.Contexts;
using RuntimeCascade = global::Torpor.Mapping.Cascade;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>
/// Which cascades make a collection the owner of its children, in the runtime's own flags: the
/// generator reads a cascade as an integer and must mean what <c>Torpor.Mapping.Cascade</c> means.
/// </summary>
public sealed class OwnedCollectionTests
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
        await Assert.That(OwnedCollection.OwnsItsChildren((int)cascade)).IsEqualTo(owns);
    }
}
