using System.Threading.Tasks;
using Torpor.Sql;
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
            TableName.From("order_lines"),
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

    /// <summary>
    /// The select inside a locking statement is written through its <c>Accept</c>, so a decorator
    /// that overrides the select's overload writes it (ADR-0020, Decision 6).
    /// </summary>
    [Test]
    public async Task ShowsTheSelectOfALockingStatementToADecoratorOfTheSelect()
    {
        var dialect = new TracingDialect();
        var writer = new SqlTextWriter(dialect, PlaceholderStyle.Positional);

        Locked(NoKeyUpdateLock.Create()).Accept(writer);

        await Assert
            .That(writer.ToString())
            .IsEqualTo(
                "/* select */ SELECT \"id\" FROM \"jobs\" WHERE \"id\" = $1 FOR NO KEY UPDATE"
            );
    }

    /// <summary>The lock is written through its <c>Accept</c> too, so a decorator of a lock's overload writes it.</summary>
    [Test]
    public async Task ShowsTheLockOfALockingStatementToADecoratorOfThatLock()
    {
        var dialect = new TracingDialect();
        var writer = new SqlTextWriter(dialect, PlaceholderStyle.Positional);

        Locked(UpdateLock.Create()).Accept(writer);

        await Assert
            .That(writer.ToString())
            .IsEqualTo(
                "/* select */ SELECT \"id\" FROM \"jobs\" WHERE \"id\" = $1 /* lock */ FOR UPDATE"
            );
    }

    private static LockingSelectStatement Locked(SqlRowLock rowLock) =>
        LockingSelectStatement.Of(
            SelectStatement.From(
                TableName.From("jobs"),
                [ColumnReference.Named("id")],
                Equality.Of(ColumnReference.Named("id"), ParameterReference.At(0))
            ),
            rowLock
        );

    /// <summary>PostgreSQL, except that every column is qualified by the alias <c>t</c>.</summary>
    private sealed class QualifiedColumnsDialect : DelegatingDialect
    {
        public override void Write(ColumnReference expression, SqlTextWriter writer)
        {
            writer.WriteIdentifier("t");
            writer.Write('.');
            writer.WriteIdentifier(expression.Name);
        }
    }

    /// <summary>PostgreSQL, except that it marks every select and every <see cref="UpdateLock"/> it writes.</summary>
    private sealed class TracingDialect : DelegatingDialect
    {
        public override void Write(SelectStatement statement, SqlTextWriter writer)
        {
            writer.Write("/* select */ ");
            base.Write(statement, writer);
        }

        public override void Write(UpdateLock rowLock, SqlTextWriter writer)
        {
            writer.Write("/* lock */ ");
            base.Write(rowLock, writer);
        }
    }
}
