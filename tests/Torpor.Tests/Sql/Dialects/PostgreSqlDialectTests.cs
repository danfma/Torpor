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
}
