using System;
using System.Threading.Tasks;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Syntax;

namespace Torpor.Tests.Sql.Dialects;

public sealed class CriteriaSyntaxTests
{
    [Test]
    public async Task RendersEveryComparisonAndNullPredicate()
    {
        var column = ColumnReference.Named("no\"tes");
        var parameter = ParameterReference.At(0);

        var nodes = (SqlExpression[])
            [
                Inequality.Of(column, parameter),
                LessThan.Of(column, parameter),
                LessThanOrEqual.Of(column, parameter),
                GreaterThan.Of(column, parameter),
                GreaterThanOrEqual.Of(column, parameter),
                Like.Of(column, parameter),
                IsNull.Of(column),
                IsNotNull.Of(column),
                FalsePredicate.Create(),
                InPredicate.Of(column, [parameter, ParameterReference.At(1)]),
                InArrayPredicate.Of(column, parameter),
            ];

        var expected = (string[])
            [
                "\"no\"\"tes\" <> $1",
                "\"no\"\"tes\" < $1",
                "\"no\"\"tes\" <= $1",
                "\"no\"\"tes\" > $1",
                "\"no\"\"tes\" >= $1",
                "\"no\"\"tes\" LIKE $1",
                "\"no\"\"tes\" IS NULL",
                "\"no\"\"tes\" IS NOT NULL",
                "FALSE",
                "\"no\"\"tes\" IN ($1, $2)",
                "\"no\"\"tes\" = ANY($1)",
            ];

        for (var i = 0; i < nodes.Length; i++)
        {
            await Assert.That(Render(nodes[i])).IsEqualTo(expected[i]);
        }
    }

    [Test]
    public async Task MixedGroupsPreservePrecedence()
    {
        var a = Equality.Of(ColumnReference.Named("a"), ParameterReference.At(0));
        var b = Equality.Of(ColumnReference.Named("b"), ParameterReference.At(1));
        var group = Conjunction.Of([Disjunction.Of([a, b]), Negation.Of(a)]);

        await Assert
            .That(Render(group))
            .IsEqualTo("(\"a\" = $1 OR \"b\" = $2) AND NOT (\"a\" = $1)");
    }

    [Test]
    public async Task StatementOwnsOrderAndPagingInBothPlaceholderStyles()
    {
        var column = ColumnReference.Named("id");

        var statement = SelectStatement.From(
            TableName.From("or\"ders"),
            [column],
            null,
            [AscendingOrder.Of(column), DescendingOrder.Of(ColumnReference.Named("number"))],
            ParameterReference.At(0),
            ParameterReference.At(1)
        );

        await Assert
            .That(Render(statement))
            .IsEqualTo(
                "SELECT \"id\" FROM \"or\"\"ders\" ORDER BY \"id\" ASC, \"number\" DESC LIMIT $1 OFFSET $2"
            );

        await Assert
            .That(Render(statement, PlaceholderStyle.Named))
            .IsEqualTo(
                "SELECT \"id\" FROM \"or\"\"ders\" ORDER BY \"id\" ASC, \"number\" DESC LIMIT @p0 OFFSET @p1"
            );

        await Assert
            .That(
                Render(
                    SelectStatement.From(
                        TableName.From("orders"),
                        [column],
                        null,
                        [],
                        null,
                        ParameterReference.At(0)
                    )
                )
            )
            .IsEqualTo("SELECT \"id\" FROM \"orders\" OFFSET $1");
    }

    [Test]
    public async Task CountHasOnlyTableAndPredicate()
    {
        await Assert
            .That(Render(CountStatement.From(TableName.From("orders"), null)))
            .IsEqualTo("SELECT COUNT(*) FROM \"orders\"");
    }

    [Test]
    public async Task NewFactoriesRejectInvalidStructureAndCopyLists()
    {
        var column = ColumnReference.Named("id");
        var term = Equality.Of(column, ParameterReference.At(0));
        await Assert.That(() => Inequality.Of(null!, term)).Throws<ArgumentNullException>();
        await Assert.That(() => LessThan.Of(term, null!)).Throws<ArgumentNullException>();
        await Assert.That(() => LessThanOrEqual.Of(null!, term)).Throws<ArgumentNullException>();
        await Assert.That(() => GreaterThan.Of(term, null!)).Throws<ArgumentNullException>();
        await Assert.That(() => GreaterThanOrEqual.Of(null!, term)).Throws<ArgumentNullException>();
        await Assert.That(() => Like.Of(term, null!)).Throws<ArgumentNullException>();
        await Assert.That(() => IsNull.Of(null!)).Throws<ArgumentNullException>();
        await Assert.That(() => IsNotNull.Of(null!)).Throws<ArgumentNullException>();
        await Assert.That(() => Negation.Of(null!)).Throws<ArgumentNullException>();
        await Assert.That(() => AscendingOrder.Of(null!)).Throws<ArgumentNullException>();
        await Assert.That(() => DescendingOrder.Of(null!)).Throws<ArgumentNullException>();
        await Assert.That(() => Disjunction.Of([term])).Throws<ArgumentException>();
        await Assert.That(() => InPredicate.Of(column, [])).Throws<ArgumentException>();
        await Assert
            .That(() => InArrayPredicate.Of(null!, ParameterReference.At(0)))
            .Throws<ArgumentNullException>();
        await Assert.That(() => InArrayPredicate.Of(column, null!)).Throws<ArgumentNullException>();
        await Assert.That(() => CountStatement.From(default, null)).Throws<ArgumentException>();
        var terms = new SqlExpression[] { term, term };
        var group = Disjunction.Of(terms);
        terms[0] = FalsePredicate.Create();
        await Assert.That(Render(group)).IsEqualTo("\"id\" = $1 OR \"id\" = $1");
    }

    private static string Render(
        SqlExpression node,
        PlaceholderStyle style = PlaceholderStyle.Positional
    )
    {
        var writer = new SqlTextWriter(PostgreSqlDialect.Instance, style);
        node.Accept(writer);
        return writer.ToString();
    }

    private static string Render(
        SqlStatement node,
        PlaceholderStyle style = PlaceholderStyle.Positional
    )
    {
        var writer = new SqlTextWriter(PostgreSqlDialect.Instance, style);
        node.Accept(writer);
        return writer.ToString();
    }
}
