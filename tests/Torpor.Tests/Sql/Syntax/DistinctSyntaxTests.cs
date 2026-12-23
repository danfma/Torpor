using System;
using System.Threading.Tasks;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Syntax;

namespace Torpor.Tests.Sql.Syntax;

/// <summary>ADR-0041, slice 2: the <c>DISTINCT</c> select and the count of its rows.</summary>
public sealed class DistinctSyntaxTests
{
    private static readonly TableName Orders = TableName.From("sales", "orders");

    [Test]
    public async Task ADistinctSelectRendersWithItsOrderAndPaging()
    {
        var statement = DistinctSelectStatement.From(
            Orders,
            [ColumnReference.Named("status"), ColumnReference.Named("tenant_id")],
            Equality.Of(ColumnReference.Named("tenant_id"), ParameterReference.At(0)),
            [DescendingOrder.Of(ColumnReference.Named("status"))],
            ParameterReference.At(1),
            ParameterReference.At(2)
        );

        await Assert
            .That(Render(statement))
            .IsEqualTo(
                "SELECT DISTINCT \"status\", \"tenant_id\" FROM \"sales\".\"orders\""
                    + " WHERE \"tenant_id\" = $1 ORDER BY \"status\" DESC LIMIT $2 OFFSET $3"
            );
    }

    [Test]
    public async Task ADistinctSelectRendersWithoutTheClausesItDoesNotHave()
    {
        var statement = DistinctSelectStatement.From(
            Orders,
            [ColumnReference.Named("status")],
            where: null
        );

        await Assert
            .That(Render(statement))
            .IsEqualTo("SELECT DISTINCT \"status\" FROM \"sales\".\"orders\"");
    }

    [Test]
    public async Task ADistinctCountWrapsItsSelect()
    {
        var select = DistinctSelectStatement.From(
            Orders,
            [ColumnReference.Named("status")],
            Equality.Of(ColumnReference.Named("tenant_id"), ParameterReference.At(0))
        );

        await Assert
            .That(Render(DistinctCountStatement.Of(select)))
            .IsEqualTo(
                "SELECT COUNT(*) FROM (SELECT DISTINCT \"status\" FROM \"sales\".\"orders\""
                    + " WHERE \"tenant_id\" = $1) AS d"
            );
    }

    [Test]
    public async Task ADistinctCountRefusesASelectThatIsOrderedOrPaged()
    {
        ColumnReference[] columns = [ColumnReference.Named("status")];
        SqlOrder[] order = [AscendingOrder.Of(columns[0])];
        var paging = ParameterReference.At(0);

        await Assert
            .That(() => Counted(columns, order, limit: null, offset: null))
            .Throws<ArgumentException>();

        await Assert
            .That(() => Counted(columns, [], paging, offset: null))
            .Throws<ArgumentException>();

        await Assert
            .That(() => Counted(columns, [], limit: null, paging))
            .Throws<ArgumentException>();

        await Assert.That(() => DistinctCountStatement.Of(null!)).Throws<ArgumentNullException>();
    }

    [Test]
    public async Task ADistinctSelectRefusesNoTableOrNoColumn()
    {
        await Assert
            .That(() => DistinctSelectStatement.From(default, [ColumnReference.Named("a")], null))
            .Throws<ArgumentException>();

        await Assert
            .That(() => DistinctSelectStatement.From(Orders, [], null))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task ADistinctSelectRefusesANullColumnOrANullSortKey()
    {
        ColumnReference[] columns = [ColumnReference.Named("a")];

        await Assert
            .That(() => DistinctSelectStatement.From(Orders, [null!], null))
            .Throws<ArgumentException>();

        await Assert
            .That(() => DistinctSelectStatement.From(Orders, columns, null, [null!], null, null))
            .Throws<ArgumentNullException>();
    }

    private static DistinctCountStatement Counted(
        ColumnReference[] columns,
        SqlOrder[] order,
        ParameterReference? limit,
        ParameterReference? offset
    ) =>
        DistinctCountStatement.Of(
            DistinctSelectStatement.From(Orders, columns, null, order, limit, offset)
        );

    private static string Render(SqlStatement statement) =>
        new SqlRenderer(PostgreSqlDialect.Instance, PlaceholderStyle.Positional).Render(statement);
}
