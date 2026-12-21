using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Syntax;

namespace Torpor.Tests.Sql.Syntax;

/// <summary>Validation, rendering, quoting, and decorator traversal for join syntax nodes (ADR-0035).</summary>
public sealed class JoinSyntaxTests
{
    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments(" ")]
    public async Task RejectsBlankAliasesAndColumnNames(string? invalid)
    {
        var table = TableName.From("tags");
        var column = QualifiedColumnReference.Of("t", "id");

        await Assert.That(() => TableAlias.Of(table, invalid!)).Throws<ArgumentException>();
        await Assert
            .That(() => QualifiedColumnReference.Of(invalid!, "id"))
            .Throws<ArgumentException>();
        await Assert
            .That(() => QualifiedColumnReference.Of("t", invalid!))
            .Throws<ArgumentException>();
        await Assert.That(() => AliasedColumn.Of(column, invalid!)).Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsInvalidJoinNodeArguments()
    {
        var from = TableAlias.Of(TableName.From("tags"), "t");
        var joinTable = TableAlias.Of(TableName.From("course_tags"), "j");
        var on = Equality.Of(
            QualifiedColumnReference.Of("j", "tag_id"),
            QualifiedColumnReference.Of("t", "id")
        );
        var join = InnerJoinClause.Of(joinTable, on);
        var id = QualifiedColumnReference.Of("t", "id");

        await Assert.That(() => TableAlias.Of(default, "t")).Throws<ArgumentException>();
        await Assert
            .That(() => AliasedColumn.Of(null!, "owner_id"))
            .Throws<ArgumentNullException>();
        await Assert.That(() => InnerJoinClause.Of(null!, on)).Throws<ArgumentNullException>();
        await Assert
            .That(() => InnerJoinClause.Of(joinTable, null!))
            .Throws<ArgumentNullException>();
        await Assert
            .That(() => JoinSelectStatement.From(null!, [id], [join]))
            .Throws<ArgumentNullException>();
        await Assert
            .That(() => JoinSelectStatement.From(from, [], [join]))
            .Throws<ArgumentException>();
        await Assert
            .That(() => JoinSelectStatement.From(from, [null!], [join]))
            .Throws<ArgumentException>();
        await Assert
            .That(() => JoinSelectStatement.From(from, [id], []))
            .Throws<ArgumentException>();
        await Assert
            .That(() => JoinSelectStatement.From(from, [id], [null!]))
            .Throws<ArgumentException>();

        var duplicateAlias = InnerJoinClause.Of(TableAlias.Of(TableName.From("other"), "t"), on);

        await Assert
            .That(() => JoinSelectStatement.From(from, [id], [duplicateAlias]))
            .Throws<ArgumentException>();

        var duplicateJoinAlias = InnerJoinClause.Of(
            TableAlias.Of(TableName.From("other"), "j"),
            on
        );

        await Assert
            .That(() => JoinSelectStatement.From(from, [id], [join, duplicateJoinAlias]))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsNullWriterOnAccept()
    {
        var from = TableAlias.Of(TableName.From("tags"), "t");
        var joinTable = TableAlias.Of(TableName.From("course_tags"), "j");
        var qualified = QualifiedColumnReference.Of("j", "tag_id");
        var aliased = AliasedColumn.Of(qualified, "__torpor_owner_0");
        var on = Equality.Of(qualified, QualifiedColumnReference.Of("t", "id"));
        var join = InnerJoinClause.Of(joinTable, on);
        var statement = JoinSelectStatement.From(from, [aliased], [join]);

        await Assert.That(() => from.Accept(null!)).Throws<ArgumentNullException>();
        await Assert.That(() => qualified.Accept(null!)).Throws<ArgumentNullException>();
        await Assert.That(() => aliased.Accept(null!)).Throws<ArgumentNullException>();
        await Assert.That(() => join.Accept(null!)).Throws<ArgumentNullException>();
        await Assert.That(() => statement.Accept(null!)).Throws<ArgumentNullException>();
    }

    [Test]
    public async Task CopiesProjectionAndJoinArraysDefensively()
    {
        var from = TableAlias.Of(TableName.From("tags"), "t");
        var joinTable = TableAlias.Of(TableName.From("course_tags"), "j");
        var on = Equality.Of(
            QualifiedColumnReference.Of("j", "tag_id"),
            QualifiedColumnReference.Of("t", "id")
        );
        var join = InnerJoinClause.Of(joinTable, on);
        var firstColumn = QualifiedColumnReference.Of("t", "id");
        var columns = new SqlExpression[] { firstColumn };
        var joins = new[] { join };

        var statement = JoinSelectStatement.From(from, columns, joins);

        columns[0] = QualifiedColumnReference.Of("t", "other");
        joins[0] = InnerJoinClause.Of(TableAlias.Of(TableName.From("other"), "x"), on);

        await Assert.That(statement.Columns[0]).IsSameReferenceAs(firstColumn);
        await Assert.That(statement.Joins[0]).IsSameReferenceAs(join);
    }

    [Test]
    public async Task RendersPositionalAndNamedPlaceholdersWithPostgreSqlDialect()
    {
        var statement = SampleJoinSelect();

        var positional = new SqlRenderer(PostgreSqlDialect.Instance, PlaceholderStyle.Positional);
        var named = new SqlRenderer(PostgreSqlDialect.Instance, PlaceholderStyle.Named);

        await Assert
            .That(positional.Render(statement))
            .IsEqualTo(
                "SELECT \"t\".\"id\", \"t\".\"name\", \"j\".\"course_id\" AS \"__torpor_owner_0\" "
                    + "FROM \"catalog\".\"tags\" AS \"t\" "
                    + "INNER JOIN \"catalog\".\"course\"\"tags\" AS \"j\" ON \"j\".\"tag_id\" = \"t\".\"id\" "
                    + "WHERE \"j\".\"course_id\" = $1"
            );

        await Assert
            .That(named.Render(statement))
            .IsEqualTo(
                "SELECT \"t\".\"id\", \"t\".\"name\", \"j\".\"course_id\" AS \"__torpor_owner_0\" "
                    + "FROM \"catalog\".\"tags\" AS \"t\" "
                    + "INNER JOIN \"catalog\".\"course\"\"tags\" AS \"j\" ON \"j\".\"tag_id\" = \"t\".\"id\" "
                    + "WHERE \"j\".\"course_id\" = @p0"
            );
    }

    [Test]
    public async Task RendersJoinSelectWithoutWhereWhenOmitted()
    {
        var statement = JoinSelectStatement.From(
            TableAlias.Of(TableName.From("tags"), "t"),
            [QualifiedColumnReference.Of("t", "id")],
            [
                InnerJoinClause.Of(
                    TableAlias.Of(TableName.From("course_tags"), "j"),
                    Equality.Of(
                        QualifiedColumnReference.Of("j", "tag_id"),
                        QualifiedColumnReference.Of("t", "id")
                    )
                ),
            ]
        );

        var renderer = new SqlRenderer(PostgreSqlDialect.Instance, PlaceholderStyle.Positional);

        await Assert
            .That(renderer.Render(statement))
            .IsEqualTo(
                "SELECT \"t\".\"id\" FROM \"tags\" AS \"t\" "
                    + "INNER JOIN \"course_tags\" AS \"j\" ON \"j\".\"tag_id\" = \"t\".\"id\""
            );
    }

    [Test]
    public async Task VisitsEveryChildNodeThroughDecoratingDialect()
    {
        var dialect = new RecordingJoinDialect();
        var writer = new SqlTextWriter(dialect, PlaceholderStyle.Positional);

        SampleJoinSelect().Accept(writer);

        await Assert
            .That(string.Join(", ", dialect.Visited))
            .IsEqualTo(
                "JoinSelectStatement, "
                    + "QualifiedColumnReference(t.id), "
                    + "QualifiedColumnReference(t.name), "
                    + "AliasedColumn(__torpor_owner_0), "
                    + "QualifiedColumnReference(j.course_id), "
                    + "TableAlias(catalog.tags AS t), "
                    + "InnerJoinClause, "
                    + "TableAlias(catalog.course\"tags AS j), "
                    + "QualifiedColumnReference(j.tag_id), "
                    + "QualifiedColumnReference(t.id), "
                    + "QualifiedColumnReference(j.course_id)"
            );
    }

    [Test]
    public async Task QuotesEveryIdentifierThroughQuotingBracketAndQuotingDialects()
    {
        var bracket = new SqlRenderer(new QuotingBracketDialect(), PlaceholderStyle.Positional);

        await Assert
            .That(bracket.Render(SampleJoinSelect()))
            .IsEqualTo(
                "SELECT [t].[id], [t].[name], [j].[course_id] AS [__torpor_owner_0] "
                    + "FROM [catalog].[tags] AS [t] "
                    + "INNER JOIN [catalog].[course\"tags] AS [j] ON [j].[tag_id] = [t].[id] "
                    + "WHERE [j].[course_id] = $1"
            );

        var quoting = new QuotingDialect(identifier => $"<{identifier}>");
        var writer = new SqlTextWriter(quoting, PlaceholderStyle.Positional);

        writer.WriteIdentifier("course_tags");

        await Assert.That(writer.ToString()).IsEqualTo("<course_tags>");
        await Assert
            .That(() => quoting.Write(SampleJoinSelect(), writer))
            .Throws<NotSupportedException>();
        await Assert
            .That(() => quoting.Write(TableAlias.Of(TableName.From("tags"), "t"), writer))
            .Throws<NotSupportedException>();
        await Assert
            .That(() => quoting.Write(QualifiedColumnReference.Of("t", "id"), writer))
            .Throws<NotSupportedException>();
        await Assert
            .That(() =>
                quoting.Write(
                    AliasedColumn.Of(QualifiedColumnReference.Of("j", "course_id"), "k"),
                    writer
                )
            )
            .Throws<NotSupportedException>();
        await Assert
            .That(() =>
                quoting.Write(
                    InnerJoinClause.Of(
                        TableAlias.Of(TableName.From("course_tags"), "j"),
                        Equality.Of(
                            QualifiedColumnReference.Of("j", "tag_id"),
                            QualifiedColumnReference.Of("t", "id")
                        )
                    ),
                    writer
                )
            )
            .Throws<NotSupportedException>();
    }

    private static JoinSelectStatement SampleJoinSelect() =>
        JoinSelectStatement.From(
            TableAlias.Of(TableName.From("catalog", "tags"), "t"),
            [
                QualifiedColumnReference.Of("t", "id"),
                QualifiedColumnReference.Of("t", "name"),
                AliasedColumn.Of(QualifiedColumnReference.Of("j", "course_id"), "__torpor_owner_0"),
            ],
            [
                InnerJoinClause.Of(
                    TableAlias.Of(TableName.From("catalog", "course\"tags"), "j"),
                    Equality.Of(
                        QualifiedColumnReference.Of("j", "tag_id"),
                        QualifiedColumnReference.Of("t", "id")
                    )
                ),
            ],
            Equality.Of(QualifiedColumnReference.Of("j", "course_id"), ParameterReference.At(0))
        );

    private sealed class RecordingJoinDialect : DelegatingDialect
    {
        public List<string> Visited { get; } = [];

        public override void Write(JoinSelectStatement statement, SqlTextWriter writer)
        {
            Visited.Add(nameof(JoinSelectStatement));
            base.Write(statement, writer);
        }

        public override void Write(TableAlias tableAlias, SqlTextWriter writer)
        {
            Visited.Add($"TableAlias({tableAlias.Table} AS {tableAlias.Alias})");
            base.Write(tableAlias, writer);
        }

        public override void Write(InnerJoinClause clause, SqlTextWriter writer)
        {
            Visited.Add(nameof(InnerJoinClause));
            base.Write(clause, writer);
        }

        public override void Write(AliasedColumn expression, SqlTextWriter writer)
        {
            Visited.Add($"AliasedColumn({expression.Alias})");
            base.Write(expression, writer);
        }

        public override void Write(QualifiedColumnReference expression, SqlTextWriter writer)
        {
            Visited.Add($"QualifiedColumnReference({expression.Alias}.{expression.Name})");
            base.Write(expression, writer);
        }
    }
}
