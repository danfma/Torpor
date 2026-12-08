using System.Threading.Tasks;
using Torpor.Generators.Contexts;
using Torpor.Generators.Mapping;
using RuntimeCascade = global::Torpor.Mapping.Cascade;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>
/// What a collection owns of its children, as a context reads it from the mapping model, in the
/// runtime's own cascade flags: the generator reads a cascade as an integer and must mean what
/// <c>Torpor.Mapping.Cascade</c> means.
/// </summary>
public sealed class ChildCollectionTests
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
        await Assert.That(CollectionOf(cascade, null).OwnsItsChildren).IsEqualTo(owns);
    }

    [Test]
    [Arguments(RuntimeCascade.None, null, nameof(ChildOwnership.None))]
    [Arguments(RuntimeCascade.All, null, nameof(ChildOwnership.None))]
    [Arguments(
        RuntimeCascade.All | RuntimeCascade.DeleteOrphans,
        null,
        nameof(ChildOwnership.Rows)
    )]
    [Arguments(
        RuntimeCascade.All | RuntimeCascade.DeleteOrphans,
        "order_id",
        nameof(ChildOwnership.RowsAndKey)
    )]
    public async Task AContextReadsWhatACollectionOwnsFromItsCascadeAndItsKey(
        RuntimeCascade cascade,
        string? keyColumn,
        string ownership
    )
    {
        var collection = ChildCollection.Of(CollectionOf(cascade, keyColumn));

        await Assert.That(collection.Ownership.ToString()).IsEqualTo(ownership);
        await Assert.That(collection.Name).IsEqualTo("Lines");
        await Assert.That(collection.ChildIdentity).IsEqualTo("Shop.OrderLine");
    }

    private static CollectionMap CollectionOf(RuntimeCascade cascade, string? keyColumn) =>
        new(
            0,
            "Lines",
            "_lines",
            "global::Shop.OrderLine",
            "Shop.OrderLine",
            "Shop.OrderLine",
            keyColumn is null ? "_order" : null,
            (int)cascade,
            null,
            KeyColumn: keyColumn
        );
}
