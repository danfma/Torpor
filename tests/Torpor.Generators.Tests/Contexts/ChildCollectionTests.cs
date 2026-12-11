using System.Linq;
using System.Threading.Tasks;
using Torpor.Generators.Contexts;
using Torpor.Generators.Mapping;
using Torpor.Generators.Pipeline;
using RuntimeCascade = global::Torpor.Mapping.Cascade;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>
/// What a collection owns of its children, as a context reads it from the mapping model, and the
/// order of the three states, which the choice of an entity's owner relies on.
/// </summary>
public sealed class ChildCollectionTests
{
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

    [Test]
    public async Task OwningTheKeyRanksAboveOwningTheRowsAndThatAboveOwningNothing()
    {
        var ranked = new[] { ChildOwnership.Rows, ChildOwnership.RowsAndKey, ChildOwnership.None }
            .OrderByDescending(ownership => ownership)
            .Select(ownership => ownership.ToString());

        await Assert.That(string.Join(" > ", ranked)).IsEqualTo("RowsAndKey > Rows > None");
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
            KeyColumns: keyColumn is null ? default : EquatableArray.From([keyColumn])
        );
}
