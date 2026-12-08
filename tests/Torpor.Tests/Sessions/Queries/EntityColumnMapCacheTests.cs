using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Queries;
using Torpor.Sql;
using Torpor.Tests.Sessions.Fakes;

namespace Torpor.Tests.Sessions.Queries;

/// <summary>
/// The column-map cache of one entity (ADR-0006, Decision 8): keyed by command text, bounded,
/// validated against the full header on every execution, and replaced when the header changed.
/// </summary>
public sealed class EntityColumnMapCacheTests
{
    private const string Query = "SELECT * FROM orders";

    private static readonly EntityShape Shape = EntityShape.Create(
        TableName.From("orders"),
        ["id", "number"],
        ["id"]
    );

    [Test]
    public async Task TheSameTextAndHeaderReuseTheCachedMap()
    {
        var cache = NewCache();

        var first = cache.For(Query, OneRowReader.WithHeader("number", "id"));
        var second = cache.For(Query, OneRowReader.WithHeader("number", "id"));

        await Assert.That(Ordinals(ref second)).IsSameReferenceAs(Ordinals(ref first));
        await Assert.That(cache.Count).IsEqualTo(1);
    }

    [Test]
    public async Task AChangedHeaderResolvesAgainAndReplacesTheStaleEntry()
    {
        var cache = NewCache();

        cache.For(Query, OneRowReader.WithHeader("id", "number"));

        var migrated = cache.For(Query, OneRowReader.WithHeader("number", "id", "total"));
        var again = cache.For(Query, OneRowReader.WithHeader("number", "id", "total"));

        await Assert.That(migrated[0]).IsEqualTo(1);
        await Assert.That(migrated[1]).IsEqualTo(0);
        await Assert.That(Ordinals(ref again)).IsSameReferenceAs(Ordinals(ref migrated));
        await Assert.That(cache.Count).IsEqualTo(1);
    }

    [Test]
    public async Task AHeaderThatChangesOnlyInCaseResolvesAgainOnce()
    {
        var cache = NewCache();
        var lower = cache.For(Query, OneRowReader.WithHeader("id", "number"));

        var upper = cache.For(Query, OneRowReader.WithHeader("ID", "NUMBER"));
        var again = cache.For(Query, OneRowReader.WithHeader("ID", "NUMBER"));

        await Assert.That(Ordinals(ref upper)).IsNotSameReferenceAs(Ordinals(ref lower));
        await Assert.That(Ordinals(ref again)).IsSameReferenceAs(Ordinals(ref upper));
        await Assert.That(upper[0]).IsEqualTo(0);
        await Assert.That(upper[1]).IsEqualTo(1);
        await Assert.That(cache.Count).IsEqualTo(1);
    }

    [Test]
    public async Task AHeaderWithOneColumnMoreIsAChangedHeader()
    {
        var cache = NewCache();
        var cached = cache.For(Query, OneRowReader.WithHeader("id", "number"));

        var wider = cache.For(Query, OneRowReader.WithHeader("id", "number", "extra"));

        await Assert.That(Ordinals(ref wider)).IsNotSameReferenceAs(Ordinals(ref cached));
    }

    [Test]
    public async Task AHeaderThatFailsToResolveLeavesTheCachedEntryInPlace()
    {
        var cache = NewCache();
        var cached = cache.For(Query, OneRowReader.WithHeader("id", "number"));

        await Assert
            .That(() => cache.For(Query, OneRowReader.WithHeader("id")))
            .ThrowsExactly<InvalidOperationException>();

        var again = cache.For(Query, OneRowReader.WithHeader("id", "number"));

        await Assert.That(Ordinals(ref again)).IsSameReferenceAs(Ordinals(ref cached));
    }

    [Test]
    public async Task TheCacheStaysWithinItsBoundUnderManyDistinctTexts()
    {
        var cache = NewCache();

        for (var text = 0; text < EntityColumnMapCache.MaxEntries * 2; text++)
        {
            var columns = cache.For($"{Query} -- {text}", OneRowReader.WithHeader("number", "id"));

            await Assert.That(columns[0]).IsEqualTo(1);
        }

        await Assert.That(cache.Count).IsEqualTo(EntityColumnMapCache.MaxEntries);
    }

    [Test]
    public async Task AFullCacheResolvesAnUncachedTextOnEveryExecution()
    {
        var cache = NewCache();

        for (var text = 0; text < EntityColumnMapCache.MaxEntries; text++)
        {
            cache.For($"{Query} -- {text}", OneRowReader.WithHeader("id", "number"));
        }

        var first = cache.For(Query, OneRowReader.WithHeader("id", "number"));
        var second = cache.For(Query, OneRowReader.WithHeader("id", "number"));

        await Assert.That(Ordinals(ref second)).IsNotSameReferenceAs(Ordinals(ref first));
        await Assert.That(cache.Count).IsEqualTo(EntityColumnMapCache.MaxEntries);
    }

    [Test]
    public async Task AFullCacheStillReplacesAStaleEntry()
    {
        var cache = NewCache();

        for (var text = 0; text < EntityColumnMapCache.MaxEntries; text++)
        {
            cache.For($"{Query} -- {text}", OneRowReader.WithHeader("id", "number"));
        }

        var migrated = cache.For($"{Query} -- 0", OneRowReader.WithHeader("number", "id"));
        var again = cache.For($"{Query} -- 0", OneRowReader.WithHeader("number", "id"));

        await Assert.That(migrated[0]).IsEqualTo(1);
        await Assert.That(Ordinals(ref again)).IsSameReferenceAs(Ordinals(ref migrated));
        await Assert.That(cache.Count).IsEqualTo(EntityColumnMapCache.MaxEntries);
    }

    [Test]
    public async Task AnAmbiguousHeaderThrowsThroughTheCacheAndCachesNothing()
    {
        var cache = NewCache();

        await Assert
            .That(() => cache.For(Query, OneRowReader.WithHeader("id", "number", "ID")))
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("matches 2 result columns");

        await Assert.That(cache.Count).IsEqualTo(0);
    }

    [Test]
    public async Task ConcurrentExecutionsNeverGetAWrongMapAndStayNearTheBound()
    {
        var cache = NewCache();
        var threads = Environment.ProcessorCount * 2;
        var texts = EntityColumnMapCache.MaxEntries * 3;
        using var start = new ManualResetEventSlim();

        var workers = Enumerable
            .Range(0, threads)
            .Select(worker =>
                Task.Run(() =>
                {
                    start.Wait();

                    var wrong = 0;

                    for (var execution = 0; execution < 2_000; execution++)
                    {
                        // Two headers alternate on one shared text, and every worker also walks
                        // distinct texts, so lookups, adds, replacements and the bound all race.
                        var reversed = (execution + worker) % 2 == 0;
                        var header = reversed
                            ? OneRowReader.WithHeader("number", "id")
                            : OneRowReader.WithHeader("id", "number");
                        var text = execution % 3 == 0 ? Query : $"{Query} -- {execution % texts}";
                        var columns = cache.For(text, header);
                        var expectedId = reversed ? 1 : 0;

                        if (columns[0] != expectedId || columns[1] != 1 - expectedId)
                        {
                            wrong++;
                        }
                    }

                    return wrong;
                })
            )
            .ToArray();

        start.Set();

        var wrongMaps = await Task.WhenAll(workers);

        await Assert.That(wrongMaps.Sum()).IsEqualTo(0);
        await Assert
            .That(cache.Count)
            .IsLessThanOrEqualTo(EntityColumnMapCache.MaxEntries + threads);
    }

    private static EntityColumnMapCache NewCache() => new(Shape, "Shop.Orders.Order");

    // The array behind a map: the same instance means the map came from the cache.
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_readerOrdinals")]
    private static extern ref int[] Ordinals(ref ColumnMap columns);
}
