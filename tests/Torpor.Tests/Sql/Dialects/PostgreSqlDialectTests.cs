using System.Linq;
using System.Threading.Tasks;
using Torpor.Sql;
using Torpor.Sql.Dialects;

namespace Torpor.Tests.Sql.Dialects;

public sealed class PostgreSqlDialectTests
{
    private static readonly PostgreSqlDialect Dialect = PostgreSqlDialect.Instance;

    private static readonly EntityShape Orders = EntityShape.Create(
        "orders",
        ["id", "customer_id", "total", "notes"],
        ["id"]
    );

    [Test]
    public async Task QuotesIdentifiers()
    {
        await Assert.That(Dialect.QuoteIdentifier("orders")).IsEqualTo("\"orders\"");
    }

    [Test]
    public async Task EscapesEmbeddedQuoteByDoubling()
    {
        await Assert.That(Dialect.QuoteIdentifier("we\"ird")).IsEqualTo("\"we\"\"ird\"");
    }

    [Test]
    public async Task RejectsNulInIdentifiers()
    {
        await Assert
            .That(() => Dialect.QuoteIdentifier("ord\0ers"))
            .Throws<System.ArgumentException>()
            .WithMessageContaining("NUL");
    }

    [Test]
    public async Task SelectsByIdWithPositionalPlaceholders()
    {
        var sql = Dialect.SelectById(Orders, PlaceholderStyle.Positional);

        await Assert
            .That(sql)
            .IsEqualTo(
                "SELECT \"id\", \"customer_id\", \"total\", \"notes\" FROM \"orders\" WHERE \"id\" = $1"
            );
    }

    [Test]
    public async Task SelectsByIdWithNamedPlaceholders()
    {
        var sql = Dialect.SelectById(Orders, PlaceholderStyle.Named);

        await Assert
            .That(sql)
            .IsEqualTo(
                "SELECT \"id\", \"customer_id\", \"total\", \"notes\" FROM \"orders\" WHERE \"id\" = @p0"
            );
    }

    [Test]
    public async Task InsertsEveryColumn()
    {
        await Assert
            .That(Dialect.Insert(Orders, PlaceholderStyle.Positional))
            .IsEqualTo(
                "INSERT INTO \"orders\" (\"id\", \"customer_id\", \"total\", \"notes\") VALUES ($1, $2, $3, $4)"
            );
        await Assert
            .That(Dialect.Insert(Orders, PlaceholderStyle.Named))
            .IsEqualTo(
                "INSERT INTO \"orders\" (\"id\", \"customer_id\", \"total\", \"notes\") VALUES (@p0, @p1, @p2, @p3)"
            );
    }

    [Test]
    public async Task UpdatesOneChangedColumn()
    {
        var sql = Dialect.Update(Orders, new ColumnSet().With(2), PlaceholderStyle.Positional);

        await Assert.That(sql).IsEqualTo("UPDATE \"orders\" SET \"total\" = $1 WHERE \"id\" = $2");
    }

    [Test]
    public async Task UpdatesSeveralChangedColumnsInOrdinalOrder()
    {
        var changed = new ColumnSet().With(3).With(1);

        await Assert
            .That(Dialect.Update(Orders, changed, PlaceholderStyle.Positional))
            .IsEqualTo(
                "UPDATE \"orders\" SET \"customer_id\" = $1, \"notes\" = $2 WHERE \"id\" = $3"
            );
        await Assert
            .That(Dialect.Update(Orders, changed, PlaceholderStyle.Named))
            .IsEqualTo(
                "UPDATE \"orders\" SET \"customer_id\" = @p0, \"notes\" = @p1 WHERE \"id\" = @p2"
            );
    }

    [Test]
    public async Task RendersCompositeKeyPredicate()
    {
        var shape = EntityShape.Create(
            "order_lines",
            ["order_id", "line", "qty"],
            ["order_id", "line"]
        );

        var sql = Dialect.Update(shape, new ColumnSet().With(2), PlaceholderStyle.Positional);

        await Assert
            .That(sql)
            .IsEqualTo(
                "UPDATE \"order_lines\" SET \"qty\" = $1 WHERE \"order_id\" = $2 AND \"line\" = $3"
            );
    }

    [Test]
    public async Task RejectsEmptyUpdate()
    {
        await Assert
            .That(() => Dialect.Update(Orders, default, PlaceholderStyle.Positional))
            .Throws<System.ArgumentException>();
    }

    [Test]
    public async Task RejectsUpdateOrdinalOutOfRange()
    {
        await Assert
            .That(() =>
                Dialect.Update(Orders, new ColumnSet().With(9), PlaceholderStyle.Positional)
            )
            .Throws<System.ArgumentException>();
    }

    [Test]
    public async Task RejectsAKeyColumnInAnUpdate()
    {
        await Assert
            .That(() =>
                Dialect.Update(Orders, new ColumnSet().With(0), PlaceholderStyle.Positional)
            )
            .Throws<System.ArgumentException>()
            .WithMessageContaining("key");
    }

    [Test]
    public async Task RejectsAKeyColumnMixedWithChangedColumns()
    {
        var changed = new ColumnSet().With(1).With(0);

        await Assert
            .That(() => Dialect.Update(Orders, changed, PlaceholderStyle.Positional))
            .Throws<System.ArgumentException>();
    }

    [Test]
    public async Task UpdatesColumnsBeyondTheInlineMask()
    {
        var names = Enumerable.Range(0, 70).Select(index => $"c{index}").ToArray();
        var shape = EntityShape.Create("wide", names, ["c0"]);
        var changed = new ColumnSet().With(65).With(2);

        await Assert
            .That(Dialect.Update(shape, changed, PlaceholderStyle.Positional))
            .IsEqualTo("UPDATE \"wide\" SET \"c2\" = $1, \"c65\" = $2 WHERE \"c0\" = $3");
    }

    [Test]
    public async Task RejectsAnOrdinalPastTheShapeBeyondTheInlineMask()
    {
        var changed = new ColumnSet().With(70);

        await Assert
            .That(() => Dialect.Update(Orders, changed, PlaceholderStyle.Positional))
            .Throws<System.ArgumentException>()
            .WithMessageContaining("out of range");
    }

    [Test]
    public async Task RejectsAnUnknownPlaceholderStyleInEveryStatement()
    {
        var unknown = (PlaceholderStyle)99;

        await Assert
            .That(() => Dialect.SelectById(Orders, unknown))
            .Throws<System.ArgumentOutOfRangeException>();

        await Assert
            .That(() => Dialect.Insert(Orders, unknown))
            .Throws<System.ArgumentOutOfRangeException>();

        await Assert
            .That(() => Dialect.Update(Orders, new ColumnSet().With(1), unknown))
            .Throws<System.ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task EscapesQuotesInTableAndColumnNamesOfEveryStatement()
    {
        var shape = EntityShape.Create("or\"ders", ["i\"d", "no\"tes"], ["i\"d"]);

        await Assert
            .That(Dialect.SelectById(shape, PlaceholderStyle.Positional))
            .IsEqualTo(
                "SELECT \"i\"\"d\", \"no\"\"tes\" FROM \"or\"\"ders\" WHERE \"i\"\"d\" = $1"
            );

        await Assert
            .That(Dialect.Insert(shape, PlaceholderStyle.Positional))
            .IsEqualTo("INSERT INTO \"or\"\"ders\" (\"i\"\"d\", \"no\"\"tes\") VALUES ($1, $2)");

        await Assert
            .That(Dialect.Update(shape, new ColumnSet().With(1), PlaceholderStyle.Positional))
            .IsEqualTo("UPDATE \"or\"\"ders\" SET \"no\"\"tes\" = $1 WHERE \"i\"\"d\" = $2");
    }

    [Test]
    public async Task RejectsNulInTableAndColumnNamesOfEveryStatement()
    {
        var shape = EntityShape.Create("ord\0ers", ["id", "no\0tes"], ["id"]);

        await Assert
            .That(() => Dialect.SelectById(shape, PlaceholderStyle.Positional))
            .Throws<System.ArgumentException>();

        await Assert
            .That(() => Dialect.Insert(shape, PlaceholderStyle.Positional))
            .Throws<System.ArgumentException>();

        await Assert
            .That(() => Dialect.Update(shape, new ColumnSet().With(1), PlaceholderStyle.Positional))
            .Throws<System.ArgumentException>();
    }
}
