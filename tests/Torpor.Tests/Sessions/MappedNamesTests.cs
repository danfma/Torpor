using System;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sql;
using Torpor.Sql.Dialects;

namespace Torpor.Tests.Sessions;

/// <summary>The quoted names a factory renders for the mapped-name hole of native queries (ADR-0023, Decision 7).</summary>
public sealed class MappedNamesTests
{
    private static readonly EntityShape Plain = EntityShape.Create(
        TableName.From("orders"),
        ["id", "status"],
        ["id"]
    );

    /// <summary>Mixed case needs quotes, and an embedded quote is doubled: nothing is emitted bare.</summary>
    private static readonly EntityShape Awkward = EntityShape.Create(
        TableName.From("Sales\"Ledger", "Order Items"),
        ["Id", "Mixed\"Case"],
        ["Id"]
    );

    [Test]
    public async Task RendersTheTableAndEveryColumnQuotedByTheDialect()
    {
        var names = new MappedNames(PostgreSqlDialect.Instance, [Plain, Awkward]);

        await Assert.That(names.TableOf(Plain)).IsEqualTo("\"orders\"");
        await Assert.That(names.ColumnOf(Plain, 1)).IsEqualTo("\"status\"");
        await Assert.That(names.ColumnListOf(Plain)).IsEqualTo("\"id\", \"status\"");
        await Assert.That(names.TableOf(Awkward)).IsEqualTo("\"Sales\"\"Ledger\".\"Order Items\"");
        await Assert.That(names.ColumnOf(Awkward, 1)).IsEqualTo("\"Mixed\"\"Case\"");
        await Assert.That(names.ColumnListOf(Awkward)).IsEqualTo("\"Id\", \"Mixed\"\"Case\"");
    }

    [Test]
    public async Task RendersOnceAndKeepsWhatItRendered()
    {
        var names = new MappedNames(PostgreSqlDialect.Instance, [Plain]);

        await Assert.That(names.TableOf(Plain)).IsSameReferenceAs(names.TableOf(Plain));
        await Assert.That(names.ColumnsOf(Plain)).IsSameReferenceAs(names.ColumnsOf(Plain));
    }

    [Test]
    public async Task ARepeatedShapeIsOneEntry()
    {
        var names = new MappedNames(PostgreSqlDialect.Instance, [Plain, Plain]);

        await Assert.That(names.TableOf(Plain)).IsEqualTo("\"orders\"");
    }

    [Test]
    public async Task AShapeTheFactoryDidNotCompileIsRefused()
    {
        var names = new MappedNames(PostgreSqlDialect.Instance, [Plain]);
        var equal = EntityShape.Create(TableName.From("orders"), ["id", "status"], ["id"]);

        await Assert
            .That(() => names.TableOf(Awkward))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Sales\"Ledger");

        // The lookup is by the instance the mapping generated, as criteria find an entity.
        await Assert.That(() => names.TableOf(equal)).Throws<InvalidOperationException>();
    }
}
