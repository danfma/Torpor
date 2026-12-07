using System;
using Torpor.Sql.Syntax;

namespace Torpor.Samples.Tests.Dialects;

/// <summary>
/// A dialect declared outside Torpor, in an assembly without <c>InternalsVisibleTo</c>: it quotes
/// with brackets and writes keywords in lower case, so its output cannot be PostgreSQL's by accident.
/// Like any dialect, it owns its operator precedence: a compound operand of <c>=</c> is
/// parenthesized, and the conjunction is parenthesized as a whole.
/// </summary>
internal sealed class BracketDialect : ISqlDialect
{
    public string QuoteIdentifier(string identifier) =>
        $"[{identifier.Replace("]", "]]", StringComparison.Ordinal)}]";

    public void Write(SelectStatement statement, SqlTextWriter writer)
    {
        writer.Write("select ");
        WriteList(statement.Columns, writer);
        writer.Write(" from ");
        writer.WriteIdentifier(statement.Table);

        if (statement.Where is { } where)
        {
            writer.Write(" where ");
            where.Accept(writer);
        }
    }

    public void Write(InsertStatement statement, SqlTextWriter writer)
    {
        writer.Write("insert into ");
        writer.WriteIdentifier(statement.Table);
        writer.Write('(');
        WriteList(statement.Columns, writer);
        writer.Write(") values (");
        WriteList(statement.Values, writer);
        writer.Write(')');
    }

    public void Write(UpdateStatement statement, SqlTextWriter writer)
    {
        var assignments = statement.Assignments;

        writer.Write("update ");
        writer.WriteIdentifier(statement.Table);
        writer.Write(" set ");

        for (var i = 0; i < assignments.Length; i++)
        {
            if (i > 0)
            {
                writer.Write(',');
            }

            assignments[i].Column.Accept(writer);
            writer.Write('=');
            assignments[i].Value.Accept(writer);
        }

        writer.Write(" where ");
        statement.Where.Accept(writer);
    }

    public void Write(DeleteStatement statement, SqlTextWriter writer)
    {
        writer.Write("delete from ");
        writer.WriteIdentifier(statement.Table);
        writer.Write(" where ");
        statement.Where.Accept(writer);
    }

    public void Write(ColumnReference expression, SqlTextWriter writer) =>
        writer.WriteIdentifier(expression.Name);

    public void Write(ParameterReference expression, SqlTextWriter writer) =>
        writer.WriteParameter(expression.Index);

    public void Write(Equality expression, SqlTextWriter writer)
    {
        WriteOperand(expression.Left, writer);
        writer.Write('=');
        WriteOperand(expression.Right, writer);
    }

    public void Write(Conjunction expression, SqlTextWriter writer)
    {
        var terms = expression.Terms;

        writer.Write('(');

        for (var i = 0; i < terms.Length; i++)
        {
            if (i > 0)
            {
                writer.Write(" and ");
            }

            terms[i].Accept(writer);
        }

        writer.Write(')');
    }

    /// <summary>A column or a parameter as is; any other operand of <c>=</c> in parentheses.</summary>
    private static void WriteOperand(SqlExpression operand, SqlTextWriter writer)
    {
        if (operand is ColumnReference or ParameterReference)
        {
            operand.Accept(writer);

            return;
        }

        writer.Write('(');
        operand.Accept(writer);
        writer.Write(')');
    }

    private static void WriteList<TExpression>(
        ReadOnlySpan<TExpression> expressions,
        SqlTextWriter writer
    )
        where TExpression : SqlExpression
    {
        for (var i = 0; i < expressions.Length; i++)
        {
            if (i > 0)
            {
                writer.Write(',');
            }

            expressions[i].Accept(writer);
        }
    }
}
