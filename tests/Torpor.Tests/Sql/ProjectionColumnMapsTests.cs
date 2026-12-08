using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Torpor.Sql;
using Torpor.Tests.Sessions.Fakes;

namespace Torpor.Tests.Sql;

/// <summary>
/// The column maps of a factory's projections (ADR-0006, Decisions 7 and 8): one cache per
/// projection slot, keyed by command text and bounded like an entity's.
/// </summary>
public sealed class ProjectionColumnMapsTests
{
    private static readonly ProjectionShape Shape = ProjectionShape.Create(
        "Shop.OrderSummary",
        ProjectionMember.Needed("Id", "Id", "id"),
        ProjectionMember.Optional("Notes", "Notes", "notes")
    );

    [Test]
    public async Task ASlotKeepsOneCacheHoweverManySlotsAreAddedAfterIt()
    {
        var maps = new ProjectionColumnMaps();

        var first = maps.Of(3, Shape);

        _ = maps.Of(40, Shape);
        _ = maps.Of(0, Shape);

        await Assert.That(maps.Of(3, Shape)).IsSameReferenceAs(first);
        await Assert.That(maps.Of(40, Shape)).IsNotSameReferenceAs(first);
    }

    [Test]
    public async Task ConcurrentFirstUsesOfOneSlotShareOneCache()
    {
        var maps = new ProjectionColumnMaps();

        var caches = await Task.WhenAll(
            Enumerable.Range(0, 32).Select(_ => Task.Run(() => maps.Of(7, Shape)))
        );

        await Assert.That(caches.Distinct().Count()).IsEqualTo(1);
    }

    [Test]
    public async Task TheSameTextAndHeaderReuseTheMapAndAChangedHeaderReplacesIt()
    {
        var cache = new ProjectionColumnMaps().Of(0, Shape);

        var first = cache.For("SELECT 1", OneRowReader.WithHeader("id"));
        var again = cache.For("SELECT 1", OneRowReader.WithHeader("id"));
        var wider = cache.For("SELECT 1", OneRowReader.WithHeader("notes", "id"));

        await Assert.That(first.Has(1)).IsFalse();
        await Assert.That(Ordinals(ref again)).IsSameReferenceAs(Ordinals(ref first));
        await Assert.That(wider.Has(1)).IsTrue();
        await Assert.That(wider[0]).IsEqualTo(1);
        await Assert.That(cache.Count).IsEqualTo(1);
    }

    [Test]
    public async Task ManyDistinctTextsStayWithinTheBound()
    {
        var cache = new ProjectionColumnMaps().Of(0, Shape);

        foreach (var index in Enumerable.Range(0, 200))
        {
            _ = cache.For($"SELECT {index}", OneRowReader.WithHeader("id"));
        }

        await Assert.That(cache.Count).IsEqualTo(ColumnMapCache<ProjectionColumnMap>.MaxEntries);
    }

    // The array behind a map: the same instance means the map came from the cache.
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_readerOrdinals")]
    private static extern ref int[] Ordinals(ref ProjectionColumnMap columns);
}
