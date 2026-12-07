using System.Threading.Tasks;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Syntax;

namespace Torpor.Tests.Sql.Syntax;

/// <summary>
/// The writer is the single authority on the dialect, so a dialect that decorates another sees
/// every node, children included, even those the decorated dialect dispatches.
/// </summary>
public sealed class DecoratingDialectTests
{
    [Test]
    public async Task RendersNestedNodesThroughTheDecorator()
    {
        var dialect = new QualifiedColumnsDialect();
        var writer = new SqlTextWriter(dialect, PlaceholderStyle.Positional);

        var update = UpdateStatement.Of(
            "order_lines",
            [Assignment.Of(ColumnReference.Named("qty"), ParameterReference.At(0))],
            Conjunction.Of([
                Equality.Of(ColumnReference.Named("order_id"), ParameterReference.At(1)),
                Equality.Of(ColumnReference.Named("line"), ParameterReference.At(2)),
            ])
        );

        update.Accept(writer);

        await Assert
            .That(writer.ToString())
            .IsEqualTo(
                "UPDATE \"order_lines\" SET \"t\".\"qty\" = $1 "
                    + "WHERE \"t\".\"order_id\" = $2 AND \"t\".\"line\" = $3"
            );
    }

    /// <summary>PostgreSQL, except that every column is qualified by the alias <c>t</c>.</summary>
    private sealed class QualifiedColumnsDialect : ISqlDialect
    {
        private static readonly PostgreSqlDialect Inner = PostgreSqlDialect.Instance;

        public string QuoteIdentifier(string identifier) => Inner.QuoteIdentifier(identifier);

        public void Write(SelectStatement statement, SqlTextWriter writer) =>
            Inner.Write(statement, writer);

        public void Write(InsertStatement statement, SqlTextWriter writer) =>
            Inner.Write(statement, writer);

        public void Write(UpdateStatement statement, SqlTextWriter writer) =>
            Inner.Write(statement, writer);

        public void Write(DeleteStatement statement, SqlTextWriter writer) =>
            Inner.Write(statement, writer);

        public void Write(ColumnReference expression, SqlTextWriter writer)
        {
            writer.WriteIdentifier("t");
            writer.Write('.');
            writer.WriteIdentifier(expression.Name);
        }

        public void Write(ParameterReference expression, SqlTextWriter writer) =>
            Inner.Write(expression, writer);

        public void Write(Equality expression, SqlTextWriter writer) =>
            Inner.Write(expression, writer);

        public void Write(Conjunction expression, SqlTextWriter writer) =>
            Inner.Write(expression, writer);
    }
}
