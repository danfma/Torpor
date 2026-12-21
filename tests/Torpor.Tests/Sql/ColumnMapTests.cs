using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Torpor.Sql;
using Torpor.Tests.Sql.Syntax;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sql;

/// <summary>The column maps of ADR-0006, Decision 8.</summary>
public sealed class ColumnMapTests
{
    [Test]
    public async Task OrderedColumnsMapsEachShapeOrdinalToItself()
    {
        var columns = default(OrderedColumns);

        await Assert.That(columns[0]).IsEqualTo(0);
        await Assert.That(columns[7]).IsEqualTo(7);
    }

    [Test]
    public async Task ColumnMapReadsTheReaderOrdinalOfEachShapeOrdinal()
    {
        var columns = new ColumnMap([2, 0, 1]);

        await Assert.That(columns[0]).IsEqualTo(2);
        await Assert.That(columns[1]).IsEqualTo(0);
        await Assert.That(columns[2]).IsEqualTo(1);
    }

    [Test]
    public async Task ColumnMapRejectsNullOrdinals()
    {
        await Assert.That(() => new ColumnMap(null!)).Throws<ArgumentNullException>();
    }

    [Test]
    public async Task ColumnMapRejectsANegativeReaderOrdinal()
    {
        await Assert
            .That(() => new ColumnMap([0, -1]))
            .Throws<ArgumentOutOfRangeException>()
            .WithParameterName("readerOrdinals");
    }

    [Test]
    public async Task ColumnMapRejectsAnEmptyMap()
    {
        await Assert
            .That(() => new ColumnMap([]))
            .Throws<ArgumentException>()
            .WithParameterName("readerOrdinals");
    }

    [Test]
    public async Task ColumnMapRejectsAReaderOrdinalMappedTwice()
    {
        await Assert
            .That(() => new ColumnMap([1, 0, 1]))
            .Throws<ArgumentException>()
            .WithMessageContaining("Reader ordinal 1");
    }

    /// <summary>An ordinal above the stack-allocated presence span goes through the sorted check.</summary>
    [Test]
    public async Task ColumnMapAcceptsALargeReaderOrdinal()
    {
        var columns = new ColumnMap([1_000_000, 0, 256]);

        await Assert.That(columns[0]).IsEqualTo(1_000_000);
        await Assert.That(columns[1]).IsEqualTo(0);
        await Assert.That(columns[2]).IsEqualTo(256);
    }

    [Test]
    public async Task ColumnMapRejectsALargeReaderOrdinalMappedTwice()
    {
        await Assert
            .That(() => new ColumnMap([300, 2, 300]))
            .Throws<ArgumentException>()
            .WithMessageContaining("Reader ordinal 300");
    }

    [Test]
    public async Task ColumnMapRejectsARepeatAtTheHighestStackOrdinal()
    {
        await Assert
            .That(() => new ColumnMap([255, 0, 255]))
            .Throws<ArgumentException>()
            .WithMessageContaining("Reader ordinal 255");
    }

    /// <summary>Invalid by contract; only that it fails is promised, not how.</summary>
    [Test]
    public async Task ADefaultColumnMapCannotBeRead()
    {
        var columns = default(ColumnMap);

        await Assert.That(() => columns[0]).Throws<Exception>();
    }

    [Test]
    public async Task OnlyTorporCreatesAColumnMap()
    {
        var constructors = typeof(ColumnMap).GetConstructors(
            BindingFlags.Public | BindingFlags.Instance
        );

        await Assert.That(constructors).IsEmpty();
    }

    /// <summary>
    /// A binary contract with generated code (ADR-0006, Decision 7): a new or changed member is a
    /// break marked <c>!</c>.
    /// </summary>
    [Test]
    public async Task ThePublicSurfaceIsTheIndexer()
    {
        var members = new[] { typeof(IColumnMap), typeof(OrderedColumns), typeof(ColumnMap) }
            .SelectMany(PublicSurface.Of)
            .ToArray();

        await Assert
            .That(members)
            .IsEquivalentTo(
                [
                    "IColumnMap.abstract Int32 Item { get; }",
                    "OrderedColumns.Int32 Item { get; }",
                    "ColumnMap.Int32 Item { get; }",
                ],
                CollectionOrdering.Matching
            );
    }
}
