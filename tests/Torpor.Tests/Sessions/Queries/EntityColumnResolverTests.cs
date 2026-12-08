using System;
using System.Globalization;
using System.Threading.Tasks;
using Torpor.Sessions.Queries;
using Torpor.Sql;

namespace Torpor.Tests.Sessions.Queries;

/// <summary>The matching rules of an entity's result columns (ADR-0006, Decision 8).</summary>
public sealed class EntityColumnResolverTests
{
    private const string Entity = "Shop.Orders.Order";

    private static readonly EntityShape Shape = EntityShape.Create(
        TableName.From("orders"),
        ["id", "number", "placed_at"],
        ["id"]
    );

    [Test]
    public async Task MapsEachShapeColumnToTheResultColumnOfTheSameName()
    {
        var columns = EntityColumnResolver.Resolve(Shape, Entity, ["placed_at", "id", "number"]);

        await Assert.That(columns[0]).IsEqualTo(1);
        await Assert.That(columns[1]).IsEqualTo(2);
        await Assert.That(columns[2]).IsEqualTo(0);
    }

    [Test]
    public async Task ExplainsThatAGeneratedVersionMustBeSelectedExplicitly()
    {
        var shape = EntityShape.Create(
            TableName.From("boards"),
            ["id", "xmin", "title"],
            ["id"],
            "xmin",
            tenantColumn: null,
            tenantProviderType: null,
            versionGenerated: true
        );

        await Assert
            .That(() => EntityColumnResolver.Resolve(shape, Entity, ["id", "title"]))
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("(missing: xmin;")
            .And.HasMessageContaining(
                "'xmin' is the entity's generated version; a database may not return it from SELECT *, so select it explicitly."
            );
    }

    [Test]
    public async Task DoesNotMentionAGeneratedVersionWhenAnotherColumnIsMissing()
    {
        var shape = EntityShape.Create(
            TableName.From("boards"),
            ["id", "xmin", "title"],
            ["id"],
            "xmin",
            tenantColumn: null,
            tenantProviderType: null,
            versionGenerated: true
        );

        var failure = await Assert
            .That(() => EntityColumnResolver.Resolve(shape, Entity, ["id", "xmin"]))
            .ThrowsExactly<InvalidOperationException>();

        await Assert.That(failure!.Message).Contains("(missing: title;");
        await Assert.That(failure.Message).DoesNotContain("generated version");
    }

    [Test]
    public async Task MatchesNamesIgnoringCase()
    {
        var columns = EntityColumnResolver.Resolve(Shape, Entity, ["ID", "Number", "Placed_At"]);

        await Assert.That(columns[0]).IsEqualTo(0);
        await Assert.That(columns[1]).IsEqualTo(1);
        await Assert.That(columns[2]).IsEqualTo(2);
    }

    [Test]
    public async Task MatchesNamesOrdinallySoTheCultureNeverChangesAMatch()
    {
        var shape = EntityShape.Create(TableName.From("items"), ["id", "title"], ["id"]);
        var culture = CultureInfo.CurrentCulture;

        // Under Turkish casing, "I" lower-cases to a dotless "ı": a culture-aware comparison would
        // not match "ID" with "id", nor "TITLE" with "title".
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");

        try
        {
            var columns = EntityColumnResolver.Resolve(shape, Entity, ["TITLE", "ID"]);

            await Assert.That(columns[0]).IsEqualTo(1);
            await Assert.That(columns[1]).IsEqualTo(0);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Test]
    public async Task IgnoresExtraColumns()
    {
        var columns = EntityColumnResolver.Resolve(
            Shape,
            Entity,
            ["total", "id", "customer_name", "number", "placed_at"]
        );

        await Assert.That(columns[0]).IsEqualTo(1);
        await Assert.That(columns[1]).IsEqualTo(3);
        await Assert.That(columns[2]).IsEqualTo(4);
    }

    [Test]
    public async Task IgnoresRepeatedExtraColumnsAsAJoinReturnsThem()
    {
        var columns = EntityColumnResolver.Resolve(
            Shape,
            Entity,
            ["created_at", "id", "number", "created_at", "placed_at", "CREATED_AT"]
        );

        await Assert.That(columns[0]).IsEqualTo(1);
        await Assert.That(columns[1]).IsEqualTo(2);
        await Assert.That(columns[2]).IsEqualTo(4);
    }

    [Test]
    public async Task AnEmptyHeaderIsMissingEveryColumn()
    {
        await Assert
            .That(() => EntityColumnResolver.Resolve(Shape, Entity, []))
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("missing: id, number, placed_at");
    }

    [Test]
    public async Task AMissingColumnThrowsNamingTheMissingAndTheReturnedColumns()
    {
        await Assert
            .That(() => EntityColumnResolver.Resolve(Shape, Entity, ["id", "total"]))
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining(Entity)
            .And.HasMessageContaining("missing: number, placed_at")
            .And.HasMessageContaining("returned: id, total");
    }

    [Test]
    public async Task AnAmbiguousColumnThrowsNamingTheMatchingColumns()
    {
        await Assert
            .That(() =>
                EntityColumnResolver.Resolve(Shape, Entity, ["id", "number", "ID", "placed_at"])
            )
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining(Entity)
            .And.HasMessageContaining("'id' matches 2 result columns: id (0), ID (2)");
    }

    [Test]
    public async Task AnAmbiguousColumnWinsOverAMissingOne()
    {
        await Assert
            .That(() => EntityColumnResolver.Resolve(Shape, Entity, ["number", "Number"]))
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("matches 2 result columns");
    }

    [Test]
    public async Task ValidationAcceptsOneOrdinalPerShapeColumnBelowTheFieldCount()
    {
        var columns = EntityColumnResolver.Validated(Shape, [2, 0, 3], fieldCount: 4);

        await Assert.That(columns[0]).IsEqualTo(2);
        await Assert.That(columns[2]).IsEqualTo(3);
    }

    [Test]
    [Arguments(new[] { 0, 1 })]
    [Arguments(new[] { 0, 1, 2, 3 })]
    public async Task ValidationRejectsAMapWithoutOneEntryPerShapeColumn(int[] readerOrdinals)
    {
        await Assert
            .That(() => EntityColumnResolver.Validated(Shape, readerOrdinals, fieldCount: 4))
            .ThrowsExactly<ArgumentException>()
            .WithParameterName("readerOrdinals")
            .And.HasMessageContaining(
                $"{readerOrdinals.Length} reader ordinals for 3 shape columns"
            );
    }

    [Test]
    public async Task ValidationRejectsAReaderOrdinalAtOrAboveTheFieldCount()
    {
        await Assert
            .That(() => EntityColumnResolver.Validated(Shape, [0, 1, 3], fieldCount: 3))
            .ThrowsExactly<ArgumentOutOfRangeException>()
            .WithParameterName("readerOrdinals")
            .And.HasMessageContaining("Reader ordinal 3 is not below the result's 3 columns");
    }
}
