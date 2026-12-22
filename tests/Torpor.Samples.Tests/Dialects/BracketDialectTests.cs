using System.Threading.Tasks;
using Torpor.Sql;
using Torpor.Sql.Syntax;

namespace Torpor.Samples.Tests.Dialects;

/// <summary>A third-party dialect compiles against the public syntax tree alone and renders statements.</summary>
public sealed class BracketDialectTests
{
    private static readonly BracketDialect Dialect = new();

    private static readonly ColumnReference OrderId = ColumnReference.Named("order_id");

    private static readonly ColumnReference Line = ColumnReference.Named("line");

    private static readonly ColumnReference Quantity = ColumnReference.Named("qty");

    private static readonly Conjunction ByKey = Conjunction.Of([
        Equality.Of(OrderId, ParameterReference.At(1)),
        Equality.Of(Line, ParameterReference.At(2)),
    ]);

    [Test]
    public async Task RendersASelect()
    {
        var select = SelectStatement.From(
            TableName.From("order]lines"),
            [OrderId, Line, Quantity],
            ByKey
        );

        await Assert
            .That(Rendered(select))
            .IsEqualTo(
                "select [order_id],[line],[qty] from [order]]lines] where ([order_id]=@p1 and [line]=@p2)"
            );
    }

    [Test]
    public async Task RendersASchemaQualifiedTableWithEachPartQuoted()
    {
        var select = SelectStatement.From(
            TableName.From("sales", "order_lines"),
            [OrderId],
            Equality.Of(OrderId, ParameterReference.At(1))
        );

        await Assert
            .That(Rendered(select))
            .IsEqualTo("select [order_id] from [sales].[order_lines] where [order_id]=@p1");
    }

    [Test]
    public async Task RendersAnInsert()
    {
        var insert = InsertStatement.Into(
            TableName.From("order_lines"),
            [OrderId, Line],
            [ParameterReference.At(0), ParameterReference.At(1)]
        );

        await Assert
            .That(Rendered(insert))
            .IsEqualTo("insert into [order_lines]([order_id],[line]) values (@p0,@p1)");
    }

    [Test]
    public async Task RendersAnUpdateWithThePositionalStyle()
    {
        var update = UpdateStatement.Of(
            TableName.From("order_lines"),
            [Assignment.Of(Quantity, ParameterReference.At(0))],
            ByKey
        );

        var writer = new SqlTextWriter(Dialect, PlaceholderStyle.Positional);

        update.Accept(writer);

        await Assert
            .That(writer.ToString())
            .IsEqualTo("update [order_lines] set [qty]=$1 where ([order_id]=$2 and [line]=$3)");
    }

    [Test]
    public async Task ParenthesizesACompoundEqualityOperand()
    {
        var select = SelectStatement.From(
            TableName.From("order_lines"),
            [Line],
            Equality.Of(Equality.Of(OrderId, ParameterReference.At(0)), ParameterReference.At(1))
        );

        await Assert
            .That(Rendered(select))
            .IsEqualTo("select [line] from [order_lines] where ([order_id]=@p0)=@p1");
    }

    [Test]
    public async Task RendersALockingSelectWithItsOwnLockClauses()
    {
        var select = SelectStatement.From(
            TableName.From("order_lines"),
            [Line],
            Equality.Of(OrderId, ParameterReference.At(0))
        );

        await Assert
            .That(Rendered(LockingSelectStatement.Of(select, UpdateLock.Create())))
            .IsEqualTo("select [line] from [order_lines] where [order_id]=@p0 for update");

        await Assert
            .That(Rendered(LockingSelectStatement.Of(select, UpdateLockNoWait.Create())))
            .IsEqualTo("select [line] from [order_lines] where [order_id]=@p0 for update nowait");
    }

    [Test]
    public async Task WritesItsExclusiveLockForTheStrengthItsDatabaseLacks()
    {
        var select = SelectStatement.From(
            TableName.From("order_lines"),
            [Line],
            Equality.Of(OrderId, ParameterReference.At(0))
        );

        await Assert
            .That(Rendered(LockingSelectStatement.Of(select, NoKeyUpdateLock.Create())))
            .IsEqualTo("select [line] from [order_lines] where [order_id]=@p0 for update");
    }

    [Test]
    public async Task RendersAJoinSelectWithBracketQuoting()
    {
        var select = JoinSelectStatement.From(
            TableAlias.Of(TableName.From("catalog", "tags"), "t"),
            [
                QualifiedColumnReference.Of("t", "id"),
                AliasedColumn.Of(QualifiedColumnReference.Of("j", "course_id"), "__torpor_owner_0"),
            ],
            [
                InnerJoinClause.Of(
                    TableAlias.Of(TableName.From("catalog", "course]tags"), "j"),
                    Equality.Of(
                        QualifiedColumnReference.Of("j", "tag_id"),
                        QualifiedColumnReference.Of("t", "id")
                    )
                ),
            ],
            Equality.Of(QualifiedColumnReference.Of("j", "course_id"), ParameterReference.At(0))
        );

        await Assert
            .That(Rendered(select))
            .IsEqualTo(
                "select [t].[id],[j].[course_id] as [__torpor_owner_0] "
                    + "from [catalog].[tags] as [t] "
                    + "inner join [catalog].[course]]tags] as [j] on [j].[tag_id]=[t].[id] "
                    + "where [j].[course_id]=@p0"
            );
    }

    private static string Rendered(SqlStatement statement)
    {
        var writer = new SqlTextWriter(Dialect, PlaceholderStyle.Named);

        statement.Accept(writer);

        return writer.ToString();
    }
}
