using System;
using Torpor.Sql.Syntax;

namespace Torpor.Sql.Dialects;

/// <summary>
/// The PostgreSQL dialect. It always quotes identifiers, which is safe because column names follow
/// the snake_case schema contract and quoting can never change their meaning.
/// </summary>
public sealed class PostgreSqlDialect : ISqlDialect
{
    private PostgreSqlDialect() { }

    /// <summary>Gets the shared, stateless instance; the only one.</summary>
    public static PostgreSqlDialect Instance { get; } = new();

    /// <inheritdoc />
    /// <remarks>
    /// PostgreSQL identifiers cannot contain NUL, and a NUL would truncate the statement in drivers
    /// that pass it as a C string, so it is rejected instead of escaped.
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// <paramref name="identifier"/> is null, empty, whitespace, or contains the NUL character.
    /// </exception>
    public string QuoteIdentifier(string identifier)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(identifier);

        if (identifier.Contains('\0', StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "A PostgreSQL identifier cannot contain the NUL character.",
                nameof(identifier)
            );
        }

        var escaped = identifier.Contains('"', StringComparison.Ordinal)
            ? identifier.Replace("\"", "\"\"", StringComparison.Ordinal)
            : identifier;

        return string.Concat("\"", escaped, "\"");
    }

    /// <inheritdoc />
    public void Write(SelectStatement statement, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(writer);

        writer.Write("SELECT ");
        WriteList(statement.Columns, writer);
        writer.Write(" FROM ");
        writer.WriteIdentifier(statement.Table);

        if (statement.Where is { } where)
        {
            WriteWhere(where, writer);
        }
    }

    /// <inheritdoc />
    public void Write(InsertStatement statement, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(writer);

        writer.Write("INSERT INTO ");
        writer.WriteIdentifier(statement.Table);
        writer.Write(" (");
        WriteList(statement.Columns, writer);
        writer.Write(") VALUES (");
        WriteList(statement.Values, writer);
        writer.Write(')');
    }

    /// <inheritdoc />
    public void Write(UpdateStatement statement, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(writer);

        var assignments = statement.Assignments;

        writer.Write("UPDATE ");
        writer.WriteIdentifier(statement.Table);
        writer.Write(" SET ");

        for (var i = 0; i < assignments.Length; i++)
        {
            WriteSeparator(i, writer);
            assignments[i].Column.Accept(writer);
            writer.Write(" = ");
            assignments[i].Value.Accept(writer);
        }

        WriteWhere(statement.Where, writer);
    }

    /// <inheritdoc />
    public void Write(DeleteStatement statement, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(writer);

        writer.Write("DELETE FROM ");
        writer.WriteIdentifier(statement.Table);
        WriteWhere(statement.Where, writer);
    }

    /// <inheritdoc />
    public void Write(ColumnReference expression, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(writer);

        writer.WriteIdentifier(expression.Name);
    }

    /// <inheritdoc />
    public void Write(ParameterReference expression, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(writer);

        writer.WriteParameter(expression.Index);
    }

    /// <inheritdoc />
    public void Write(Equality expression, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(writer);

        WriteOperand(expression.Left, writer);
        writer.Write(" = ");
        WriteOperand(expression.Right, writer);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The terms are written without parentheses: every expression node binds at least as tightly
    /// as <c>AND</c> (<c>=</c> binds tighter, and a nested conjunction is associative). A node that
    /// binds looser, such as a future <c>OR</c>, must be parenthesized here.
    /// </remarks>
    public void Write(Conjunction expression, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(writer);

        var terms = expression.Terms;

        for (var i = 0; i < terms.Length; i++)
        {
            if (i > 0)
            {
                writer.Write(" AND ");
            }

            terms[i].Accept(writer);
        }
    }

    /// <summary>
    /// Writes an operand of <c>=</c>. A column or a parameter is written as is; any other operand is
    /// parenthesized, because <c>=</c> is non-associative (<c>a = b = c</c> is a syntax error) and
    /// binds tighter than <c>AND</c>. A node added later is parenthesized by default, which is safe.
    /// </summary>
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

    private static void WriteWhere(SqlExpression where, SqlTextWriter writer)
    {
        writer.Write(" WHERE ");
        where.Accept(writer);
    }

    private static void WriteList<TExpression>(
        ReadOnlySpan<TExpression> expressions,
        SqlTextWriter writer
    )
        where TExpression : SqlExpression
    {
        for (var i = 0; i < expressions.Length; i++)
        {
            WriteSeparator(i, writer);
            expressions[i].Accept(writer);
        }
    }

    private static void WriteSeparator(int index, SqlTextWriter writer)
    {
        if (index > 0)
        {
            writer.Write(", ");
        }
    }
}
