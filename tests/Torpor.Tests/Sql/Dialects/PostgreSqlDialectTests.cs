using System;
using System.Threading.Tasks;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Syntax;

namespace Torpor.Tests.Sql.Dialects;

/// <summary>Every node renders its exact PostgreSQL text through <c>Accept</c> and <see cref="SqlTextWriter"/>.</summary>
public sealed class PostgreSqlDialectTests
{
    private static readonly PostgreSqlDialect Dialect = PostgreSqlDialect.Instance;

    private static readonly ColumnReference Id = ColumnReference.Named("id");

    private static readonly ColumnReference Total = ColumnReference.Named("total");

    private static readonly ColumnReference Notes = ColumnReference.Named("notes");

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
            .Throws<ArgumentException>()
            .WithMessageContaining("NUL");
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments(" ")]
    public async Task RejectsANullEmptyOrWhitespaceIdentifier(string? identifier)
    {
        await Assert.That(() => Dialect.QuoteIdentifier(identifier!)).Throws<ArgumentException>();
    }

    [Test]
    public async Task RendersAColumnReferenceAsAQuotedIdentifier()
    {
        await Assert.That(Rendered(ColumnReference.Named("no\"tes"))).IsEqualTo("\"no\"\"tes\"");
    }

    [Test]
    public async Task RejectsNulInAColumnReference()
    {
        await Assert
            .That(() => Rendered(ColumnReference.Named("no\0tes")))
            .Throws<ArgumentException>()
            .WithMessageContaining("NUL");
    }

    [Test]
    public async Task RendersAParameterReferenceInEachPlaceholderStyle()
    {
        await Assert.That(Rendered(ParameterReference.At(2))).IsEqualTo("$3");
        await Assert
            .That(Rendered(ParameterReference.At(2), PlaceholderStyle.Named))
            .IsEqualTo("@p2");
    }

    [Test]
    public async Task RendersAnEquality()
    {
        await Assert
            .That(Rendered(Equality.Of(Id, ParameterReference.At(0))))
            .IsEqualTo("\"id\" = $1");
    }

    [Test]
    public async Task RendersAConjunctionWithoutParentheses()
    {
        var conjunction = Conjunction.Of([
            Equality.Of(ColumnReference.Named("order_id"), ParameterReference.At(1)),
            Equality.Of(ColumnReference.Named("line"), ParameterReference.At(2)),
            Equality.Of(ColumnReference.Named("tenant"), ParameterReference.At(3)),
        ]);

        await Assert
            .That(Rendered(conjunction))
            .IsEqualTo("\"order_id\" = $2 AND \"line\" = $3 AND \"tenant\" = $4");
    }

    [Test]
    public async Task ParenthesizesAConjunctionInsideAnEquality()
    {
        var equality = Equality.Of(
            Conjunction.Of([
                Equality.Of(Id, ParameterReference.At(0)),
                Equality.Of(Total, ParameterReference.At(1)),
            ]),
            ParameterReference.At(2)
        );

        await Assert.That(Rendered(equality)).IsEqualTo("(\"id\" = $1 AND \"total\" = $2) = $3");
    }

    [Test]
    public async Task ParenthesizesEqualitiesInsideAnEquality()
    {
        var equality = Equality.Of(
            Equality.Of(Id, ParameterReference.At(0)),
            Equality.Of(Total, ParameterReference.At(1))
        );

        await Assert.That(Rendered(equality)).IsEqualTo("(\"id\" = $1) = (\"total\" = $2)");
    }

    [Test]
    public async Task WritesNestedConjunctionsAndEqualitiesInAConjunctionBare()
    {
        // = binds tighter than AND, and AND is associative, so no term needs parentheses.
        var conjunction = Conjunction.Of([
            Conjunction.Of([
                Equality.Of(Id, ParameterReference.At(0)),
                Equality.Of(Total, ParameterReference.At(1)),
            ]),
            Equality.Of(Notes, ParameterReference.At(2)),
        ]);

        await Assert
            .That(Rendered(conjunction))
            .IsEqualTo("\"id\" = $1 AND \"total\" = $2 AND \"notes\" = $3");
    }

    [Test]
    public async Task WritesACompoundInsertValueBare()
    {
        // A VALUES item is delimited by commas, so it takes any expression unparenthesized.
        var insert = InsertStatement.Into(
            "orders",
            [Id, Notes],
            [ParameterReference.At(0), Equality.Of(Total, ParameterReference.At(1))]
        );

        await Assert
            .That(Rendered(insert))
            .IsEqualTo("INSERT INTO \"orders\" (\"id\", \"notes\") VALUES ($1, \"total\" = $2)");
    }

    [Test]
    public async Task WritesACompoundAssignedValueBare()
    {
        // SET column = takes a whole expression, so neither = nor AND needs parentheses there.
        var update = UpdateStatement.Of(
            "orders",
            [
                Assignment.Of(
                    Notes,
                    Conjunction.Of([
                        Equality.Of(Total, ParameterReference.At(0)),
                        Equality.Of(Id, ParameterReference.At(1)),
                    ])
                ),
            ],
            Equality.Of(Id, ParameterReference.At(2))
        );

        await Assert
            .That(Rendered(update))
            .IsEqualTo(
                "UPDATE \"orders\" SET \"notes\" = \"total\" = $1 AND \"id\" = $2 WHERE \"id\" = $3"
            );
    }

    [Test]
    public async Task RendersASelectWithAWhere()
    {
        var select = SelectStatement.From(
            "orders",
            [Id, Total, Notes],
            Equality.Of(Id, ParameterReference.At(0))
        );

        await Assert
            .That(Rendered(select))
            .IsEqualTo("SELECT \"id\", \"total\", \"notes\" FROM \"orders\" WHERE \"id\" = $1");
        await Assert
            .That(Rendered(select, PlaceholderStyle.Named))
            .IsEqualTo("SELECT \"id\", \"total\", \"notes\" FROM \"orders\" WHERE \"id\" = @p0");
    }

    [Test]
    public async Task RendersASelectWithoutAWhere()
    {
        var select = SelectStatement.From("orders", [Id], where: null);

        await Assert.That(Rendered(select)).IsEqualTo("SELECT \"id\" FROM \"orders\"");
    }

    [Test]
    public async Task RendersAnInsert()
    {
        var insert = InsertStatement.Into(
            "orders",
            [Id, Total, Notes],
            [ParameterReference.At(0), ParameterReference.At(1), ParameterReference.At(2)]
        );

        await Assert
            .That(Rendered(insert))
            .IsEqualTo("INSERT INTO \"orders\" (\"id\", \"total\", \"notes\") VALUES ($1, $2, $3)");
        await Assert
            .That(Rendered(insert, PlaceholderStyle.Named))
            .IsEqualTo(
                "INSERT INTO \"orders\" (\"id\", \"total\", \"notes\") VALUES (@p0, @p1, @p2)"
            );
    }

    [Test]
    public async Task RendersAnUpdateWithItsAssignmentsInOrder()
    {
        var update = UpdateStatement.Of(
            "orders",
            [
                Assignment.Of(Total, ParameterReference.At(0)),
                Assignment.Of(Notes, ParameterReference.At(1)),
            ],
            Equality.Of(Id, ParameterReference.At(2))
        );

        await Assert
            .That(Rendered(update))
            .IsEqualTo("UPDATE \"orders\" SET \"total\" = $1, \"notes\" = $2 WHERE \"id\" = $3");
        await Assert
            .That(Rendered(update, PlaceholderStyle.Named))
            .IsEqualTo("UPDATE \"orders\" SET \"total\" = @p0, \"notes\" = @p1 WHERE \"id\" = @p2");
    }

    [Test]
    public async Task RendersADeleteByItsCondition()
    {
        var delete = DeleteStatement.From("orders", Equality.Of(Id, ParameterReference.At(0)));

        await Assert.That(Rendered(delete)).IsEqualTo("DELETE FROM \"orders\" WHERE \"id\" = $1");
        await Assert
            .That(Rendered(delete, PlaceholderStyle.Named))
            .IsEqualTo("DELETE FROM \"orders\" WHERE \"id\" = @p0");
    }

    [Test]
    public async Task QuotesTheTableOfEveryStatement()
    {
        var where = Equality.Of(Id, ParameterReference.At(0));

        await Assert
            .That(Rendered(SelectStatement.From("or\"ders", [Id], where)))
            .IsEqualTo("SELECT \"id\" FROM \"or\"\"ders\" WHERE \"id\" = $1");

        await Assert
            .That(Rendered(InsertStatement.Into("or\"ders", [Id], [ParameterReference.At(0)])))
            .IsEqualTo("INSERT INTO \"or\"\"ders\" (\"id\") VALUES ($1)");

        await Assert
            .That(
                Rendered(
                    UpdateStatement.Of(
                        "or\"ders",
                        [Assignment.Of(Notes, ParameterReference.At(0))],
                        where
                    )
                )
            )
            .IsEqualTo("UPDATE \"or\"\"ders\" SET \"notes\" = $1 WHERE \"id\" = $1");
    }

    [Test]
    public async Task RejectsNulInTheTableOfEveryStatement()
    {
        var where = Equality.Of(Id, ParameterReference.At(0));

        await Assert
            .That(() => Rendered(SelectStatement.From("ord\0ers", [Id], where)))
            .Throws<ArgumentException>();

        await Assert
            .That(() =>
                Rendered(InsertStatement.Into("ord\0ers", [Id], [ParameterReference.At(0)]))
            )
            .Throws<ArgumentException>();

        await Assert
            .That(() =>
                Rendered(
                    UpdateStatement.Of(
                        "ord\0ers",
                        [Assignment.Of(Notes, ParameterReference.At(0))],
                        where
                    )
                )
            )
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsANullNodeInEveryWrite()
    {
        var writer = new SqlTextWriter(Dialect, PlaceholderStyle.Positional);

        await Assert
            .That(() => Dialect.Write((SelectStatement)null!, writer))
            .Throws<ArgumentNullException>();
        await Assert
            .That(() => Dialect.Write((InsertStatement)null!, writer))
            .Throws<ArgumentNullException>();
        await Assert
            .That(() => Dialect.Write((UpdateStatement)null!, writer))
            .Throws<ArgumentNullException>();
        await Assert
            .That(() => Dialect.Write((ColumnReference)null!, writer))
            .Throws<ArgumentNullException>();
        await Assert
            .That(() => Dialect.Write((ParameterReference)null!, writer))
            .Throws<ArgumentNullException>();
        await Assert
            .That(() => Dialect.Write((Equality)null!, writer))
            .Throws<ArgumentNullException>();
        await Assert
            .That(() => Dialect.Write((Conjunction)null!, writer))
            .Throws<ArgumentNullException>();
    }

    [Test]
    public async Task RejectsANullWriterInEveryWrite()
    {
        var where = Equality.Of(Id, ParameterReference.At(0));

        await Assert
            .That(() => Dialect.Write(SelectStatement.From("orders", [Id], where), null!))
            .Throws<ArgumentNullException>();
        await Assert
            .That(() =>
                Dialect.Write(
                    InsertStatement.Into("orders", [Id], [ParameterReference.At(0)]),
                    null!
                )
            )
            .Throws<ArgumentNullException>();
        await Assert
            .That(() =>
                Dialect.Write(
                    UpdateStatement.Of(
                        "orders",
                        [Assignment.Of(Notes, ParameterReference.At(0))],
                        where
                    ),
                    null!
                )
            )
            .Throws<ArgumentNullException>();
        await Assert.That(() => Dialect.Write(Id, null!)).Throws<ArgumentNullException>();
        await Assert
            .That(() => Dialect.Write(ParameterReference.At(0), null!))
            .Throws<ArgumentNullException>();
        await Assert.That(() => Dialect.Write(where, null!)).Throws<ArgumentNullException>();
        await Assert
            .That(() => Dialect.Write(Conjunction.Of([where, where]), null!))
            .Throws<ArgumentNullException>();
    }

    private static string Rendered(
        SqlStatement statement,
        PlaceholderStyle placeholders = PlaceholderStyle.Positional
    )
    {
        var writer = new SqlTextWriter(Dialect, placeholders);

        statement.Accept(writer);

        return writer.ToString();
    }

    private static string Rendered(
        SqlExpression expression,
        PlaceholderStyle placeholders = PlaceholderStyle.Positional
    )
    {
        var writer = new SqlTextWriter(Dialect, placeholders);

        expression.Accept(writer);

        return writer.ToString();
    }
}
