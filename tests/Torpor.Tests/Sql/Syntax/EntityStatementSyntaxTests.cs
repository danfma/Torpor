using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Syntax;

namespace Torpor.Tests.Sql.Syntax;

public sealed class EntityStatementSyntaxTests
{
    private static readonly EntityShape Orders = EntityShape.Create(
        "orders",
        ["id", "customer_id", "total", "notes"],
        ["id"]
    );

    /// <summary>A composite key whose key order (order_id, line) is not its ordinal order.</summary>
    private static readonly EntityShape OrderLines = EntityShape.Create(
        "order_lines",
        ["line", "qty", "order_id"],
        ["order_id", "line"]
    );

    private static readonly SqlRenderer Renderer = new(
        PostgreSqlDialect.Instance,
        PlaceholderStyle.Positional
    );

    [Test]
    public async Task SelectsEveryColumnByTheKey()
    {
        await Assert
            .That(Renderer.Render(new EntityStatementSyntax(Orders).SelectById()))
            .IsEqualTo(
                "SELECT \"id\", \"customer_id\", \"total\", \"notes\" FROM \"orders\" WHERE \"id\" = $1"
            );
    }

    [Test]
    public async Task InsertsEveryColumnInOrdinalOrder()
    {
        await Assert
            .That(Renderer.Render(new EntityStatementSyntax(Orders).Insert()))
            .IsEqualTo(
                "INSERT INTO \"orders\" (\"id\", \"customer_id\", \"total\", \"notes\") VALUES ($1, $2, $3, $4)"
            );
    }

    [Test]
    public async Task DeletesByTheKey()
    {
        await Assert
            .That(Renderer.Render(new EntityStatementSyntax(Orders).Delete()))
            .IsEqualTo("DELETE FROM \"orders\" WHERE \"id\" = $1");
    }

    [Test]
    public async Task DeletesByACompositeKeyInKeyOrder()
    {
        await Assert
            .That(Renderer.Render(new EntityStatementSyntax(OrderLines).Delete()))
            .IsEqualTo("DELETE FROM \"order_lines\" WHERE \"order_id\" = $1 AND \"line\" = $2");
    }

    [Test]
    public async Task UpdatesTheChangedColumnsInOrdinalOrderThenTheKey()
    {
        var changed = new ColumnSet().With(3).With(1);

        await Assert
            .That(Renderer.Render(new EntityStatementSyntax(Orders).Update(changed)))
            .IsEqualTo(
                "UPDATE \"orders\" SET \"customer_id\" = $1, \"notes\" = $2 WHERE \"id\" = $3"
            );
    }

    [Test]
    public async Task BuildsACompositeKeyInKeyOrderNotOrdinalOrder()
    {
        var syntax = new EntityStatementSyntax(OrderLines);

        await Assert.That(syntax.SelectById().Where).IsTypeOf<Conjunction>();

        await Assert
            .That(Renderer.Render(syntax.SelectById()))
            .IsEqualTo(
                "SELECT \"line\", \"qty\", \"order_id\" FROM \"order_lines\" WHERE \"order_id\" = $1 AND \"line\" = $2"
            );

        await Assert
            .That(Renderer.Render(syntax.Update(new ColumnSet().With(1))))
            .IsEqualTo(
                "UPDATE \"order_lines\" SET \"qty\" = $1 WHERE \"order_id\" = $2 AND \"line\" = $3"
            );
    }

    [Test]
    public async Task RejectsANonZeroKeyOrdinal()
    {
        var invoices = EntityShape.Create("invoices", ["number", "id", "total"], ["id"]);

        await Assert
            .That(() => new EntityStatementSyntax(invoices).Update(new ColumnSet().With(1)))
            .Throws<ArgumentException>()
            .WithMessageContaining("key");
    }

    [Test]
    public async Task RejectsEachOrdinalOfACompositeKey()
    {
        var syntax = new EntityStatementSyntax(OrderLines);

        await Assert
            .That(() => syntax.Update(new ColumnSet().With(0)))
            .Throws<ArgumentException>()
            .WithMessageContaining("key");

        await Assert
            .That(() => syntax.Update(new ColumnSet().With(2)))
            .Throws<ArgumentException>()
            .WithMessageContaining("key");
    }

    [Test]
    public async Task RejectsANullShape()
    {
        await Assert.That(() => new EntityStatementSyntax(null!)).Throws<ArgumentNullException>();
    }

    [Test]
    public async Task BuildsASingleKeyAsAnEquality()
    {
        await Assert
            .That(new EntityStatementSyntax(Orders).SelectById().Where)
            .IsTypeOf<Equality>();
    }

    [Test]
    public async Task UpdatesColumnsBeyondTheInlineMask()
    {
        var names = Enumerable.Range(0, 70).Select(index => $"c{index}").ToArray();
        var shape = EntityShape.Create("wide", names, ["c0"]);
        var changed = new ColumnSet().With(65).With(2);

        await Assert
            .That(Renderer.Render(new EntityStatementSyntax(shape).Update(changed)))
            .IsEqualTo("UPDATE \"wide\" SET \"c2\" = $1, \"c65\" = $2 WHERE \"c0\" = $3");
    }

    [Test]
    public async Task RejectsAnEmptyMask()
    {
        await Assert
            .That(() => new EntityStatementSyntax(Orders).Update(default))
            .Throws<ArgumentException>()
            .WithMessageContaining("at least one changed column");
    }

    [Test]
    public async Task RejectsAnOrdinalOutsideTheShape()
    {
        await Assert
            .That(() => new EntityStatementSyntax(Orders).Update(new ColumnSet().With(9)))
            .Throws<ArgumentException>()
            .WithMessageContaining("out of range");
    }

    [Test]
    public async Task RejectsAnOrdinalOutsideTheShapeBeyondTheInlineMask()
    {
        await Assert
            .That(() => new EntityStatementSyntax(Orders).Update(new ColumnSet().With(70)))
            .Throws<ArgumentException>()
            .WithMessageContaining("out of range");
    }

    [Test]
    public async Task RejectsAKeyOrdinal()
    {
        await Assert
            .That(() => new EntityStatementSyntax(Orders).Update(new ColumnSet().With(0)))
            .Throws<ArgumentException>()
            .WithMessageContaining("key");
    }

    [Test]
    public async Task RejectsAKeyOrdinalMixedWithChangedColumns()
    {
        var changed = new ColumnSet().With(1).With(0);

        await Assert
            .That(() => new EntityStatementSyntax(Orders).Update(changed))
            .Throws<ArgumentException>()
            .WithMessageContaining("key");
    }
}
