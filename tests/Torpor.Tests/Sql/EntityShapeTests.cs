using System;
using System.Threading.Tasks;
using Torpor.Sql;

namespace Torpor.Tests.Sql;

public sealed class EntityShapeTests
{
    [Test]
    public async Task ExposesTableColumnsAndKeyOrdinals()
    {
        var shape = EntityShape.Create("orders", ["id", "total"], ["id"]);

        await Assert.That(shape.Table).IsEqualTo("orders");
        await Assert.That(shape.ColumnCount).IsEqualTo(2);
        await Assert.That(shape.ColumnAt(1)).IsEqualTo("total");
        await Assert.That(shape.KeyOrdinals.ToArray()).IsEquivalentTo(Ints(0));
    }

    [Test]
    public async Task CopiesItsInputs()
    {
        var columns = new[] { "id", "total" };
        var shape = EntityShape.Create("orders", columns, ["id"]);

        columns[1] = "changed";

        await Assert.That(shape.ColumnAt(1)).IsEqualTo("total");
    }

    [Test]
    public async Task RejectsBlankTable()
    {
        await Assert
            .That(() => EntityShape.Create(" ", ["id"], ["id"]))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsNoColumns()
    {
        await Assert.That(() => EntityShape.Create("t", [], ["id"])).Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsNoKey()
    {
        await Assert.That(() => EntityShape.Create("t", ["id"], [])).Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsBlankColumn()
    {
        await Assert
            .That(() => EntityShape.Create("t", ["id", ""], ["id"]))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsDuplicateColumn()
    {
        await Assert
            .That(() => EntityShape.Create("t", ["id", "id"], ["id"]))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsColumnsThatDifferOnlyInCase()
    {
        await Assert
            .That(() => EntityShape.Create("t", ["id", "status", "Status"], ["id"]))
            .Throws<ArgumentException>()
            .WithMessageContaining("'status' and 'Status', which differ only in letter case");
    }

    [Test]
    public async Task RejectsUnknownKeyColumn()
    {
        await Assert
            .That(() => EntityShape.Create("t", ["id"], ["other"]))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsDuplicateKeyColumn()
    {
        await Assert
            .That(() => EntityShape.Create("t", ["id"], ["id", "id"]))
            .Throws<ArgumentException>();
    }

    private static int[] Ints(params int[] values) => values;

    [Test]
    public async Task ExposesTheVersionColumnOfAVersionedShape()
    {
        var shape = EntityShape.Create("ledgers", ["id", "version", "name"], ["id"], "version");

        await Assert.That(shape.VersionOrdinal).IsEqualTo(1);
        await Assert.That(shape.IsVersioned).IsTrue();
    }

    [Test]
    public async Task HasNoVersionWhenNoneIsGiven()
    {
        var shape = EntityShape.Create("widgets", ["id", "name"], ["id"]);

        await Assert.That(shape.VersionOrdinal).IsEqualTo(-1);
        await Assert.That(shape.IsVersioned).IsFalse();
    }

    [Test]
    public async Task RejectsAVersionColumnThatIsNotAColumn()
    {
        await Assert
            .That(() => EntityShape.Create("ledgers", ["id", "name"], ["id"], "version"))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsTheKeyAsTheVersionColumn()
    {
        await Assert
            .That(() => EntityShape.Create("ledgers", ["id", "name"], ["id"], "id"))
            .Throws<ArgumentException>();
    }
}
