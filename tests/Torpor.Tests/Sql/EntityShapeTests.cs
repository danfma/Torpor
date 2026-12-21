using System;
using System.Threading.Tasks;
using Torpor.Sql;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sql;

public sealed class EntityShapeTests
{
    [Test]
    public async Task ExposesTableColumnsAndKeyOrdinals()
    {
        var shape = EntityShape.Create(TableName.From("orders"), ["id", "total"], ["id"]);

        await Assert.That(shape.Table).IsEqualTo(TableName.From("orders"));
        await Assert.That(shape.ColumnCount).IsEqualTo(2);
        await Assert.That(shape.ColumnAt(1)).IsEqualTo("total");
        await Assert
            .That(shape.KeyOrdinals.ToArray())
            .IsEquivalentTo(Ints(0), CollectionOrdering.Matching);
    }

    [Test]
    public async Task CopiesItsInputs()
    {
        var columns = new[] { "id", "total" };
        var shape = EntityShape.Create(TableName.From("orders"), columns, ["id"]);

        columns[1] = "changed";

        await Assert.That(shape.ColumnAt(1)).IsEqualTo("total");
    }

    [Test]
    public async Task RejectsTheDefaultTable()
    {
        await Assert
            .That(() => EntityShape.Create(default, ["id"], ["id"]))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task KeepsTheSchemaOfAQualifiedTable()
    {
        var shape = EntityShape.Create(
            TableName.From("academic", "enrollments"),
            ["id", "student"],
            ["id"]
        );

        await Assert.That(shape.Table).IsEqualTo(TableName.From("academic", "enrollments"));
    }

    [Test]
    public async Task NamesAQualifiedTableWithItsSchemaInMessages()
    {
        await Assert
            .That(() =>
                EntityShape.Create(TableName.From("academic", "enrollments"), ["id"], ["missing"])
            )
            .Throws<ArgumentException>()
            .WithMessageContaining("'academic.enrollments'");
    }

    [Test]
    public async Task RejectsNoColumns()
    {
        await Assert
            .That(() => EntityShape.Create(TableName.From("t"), [], ["id"]))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsNoKey()
    {
        await Assert
            .That(() => EntityShape.Create(TableName.From("t"), ["id"], []))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsBlankColumn()
    {
        await Assert
            .That(() => EntityShape.Create(TableName.From("t"), ["id", ""], ["id"]))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsDuplicateColumn()
    {
        await Assert
            .That(() => EntityShape.Create(TableName.From("t"), ["id", "id"], ["id"]))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsColumnsThatDifferOnlyInCase()
    {
        await Assert
            .That(() => EntityShape.Create(TableName.From("t"), ["id", "status", "Status"], ["id"]))
            .Throws<ArgumentException>()
            .WithMessageContaining("'status' and 'Status', which differ only in letter case");
    }

    [Test]
    public async Task RejectsUnknownKeyColumn()
    {
        await Assert
            .That(() => EntityShape.Create(TableName.From("t"), ["id"], ["other"]))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsDuplicateKeyColumn()
    {
        await Assert
            .That(() => EntityShape.Create(TableName.From("t"), ["id"], ["id", "id"]))
            .Throws<ArgumentException>();
    }

    private static int[] Ints(params int[] values) => values;

    [Test]
    public async Task ExposesTheVersionColumnOfAVersionedShape()
    {
        var shape = EntityShape.Create(
            TableName.From("ledgers"),
            ["id", "version", "name"],
            ["id"],
            "version"
        );

        await Assert.That(shape.VersionOrdinal).IsEqualTo(1);
        await Assert.That(shape.IsVersioned).IsTrue();
    }

    [Test]
    public async Task ExposesAGeneratedVersion()
    {
        var shape = EntityShape.Create(
            TableName.From("ledgers"),
            ["id", "xmin", "name"],
            ["id"],
            "xmin",
            tenantColumn: null,
            tenantProviderType: null,
            versionGenerated: true
        );

        await Assert.That(shape.IsVersioned).IsTrue();
        await Assert.That(shape.IsVersionGenerated).IsTrue();
    }

    [Test]
    public async Task ACounterVersionIsNotGenerated()
    {
        var shape = EntityShape.Create(
            TableName.From("ledgers"),
            ["id", "version", "name"],
            ["id"],
            "version"
        );

        await Assert.That(shape.IsVersionGenerated).IsFalse();
    }

    [Test]
    public async Task RejectsAGeneratedVersionWithoutAVersionColumn()
    {
        await Assert
            .That(() =>
                EntityShape.Create(
                    TableName.From("ledgers"),
                    ["id", "name"],
                    ["id"],
                    null,
                    tenantColumn: null,
                    tenantProviderType: null,
                    versionGenerated: true
                )
            )
            .Throws<ArgumentException>()
            .WithParameterName("versionGenerated");
    }

    [Test]
    public async Task HasNoVersionWhenNoneIsGiven()
    {
        var shape = EntityShape.Create(TableName.From("widgets"), ["id", "name"], ["id"]);

        await Assert.That(shape.VersionOrdinal).IsEqualTo(-1);
        await Assert.That(shape.IsVersioned).IsFalse();
    }

    [Test]
    public async Task RejectsAVersionColumnThatIsNotAColumn()
    {
        await Assert
            .That(() =>
                EntityShape.Create(TableName.From("ledgers"), ["id", "name"], ["id"], "version")
            )
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsTheKeyAsTheVersionColumn()
    {
        await Assert
            .That(() => EntityShape.Create(TableName.From("ledgers"), ["id", "name"], ["id"], "id"))
            .Throws<ArgumentException>();
    }
}
