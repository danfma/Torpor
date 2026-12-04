using System;
using System.Text;
using Torpor.Sql.Syntax;

namespace Torpor.Sql.Dialects;

/// <summary>
/// The PostgreSQL dialect. It always quotes identifiers, which is safe because column names follow
/// the snake_case schema contract and quoting can never change their meaning.
/// </summary>
public sealed class PostgreSqlDialect : ISqlDialect
{
    /// <summary>Gets the shared, stateless instance.</summary>
    public static PostgreSqlDialect Instance { get; } = new();

    /// <inheritdoc />
    /// <remarks>
    /// PostgreSQL identifiers cannot contain NUL, and a NUL would truncate the statement in drivers
    /// that pass it as a C string, so it is rejected instead of escaped.
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// <paramref name="identifier"/> is null, empty, or contains the NUL character.
    /// </exception>
    public string QuoteIdentifier(string identifier)
    {
        ArgumentException.ThrowIfNullOrEmpty(identifier);

        if (identifier.Contains('\0', StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "A PostgreSQL identifier cannot contain the NUL character.",
                nameof(identifier)
            );
        }

        var quoted = new StringBuilder(identifier.Length + 2).Append('"');

        foreach (var character in identifier)
        {
            if (character == '"')
            {
                quoted.Append('"');
            }

            quoted.Append(character);
        }

        return quoted.Append('"').ToString();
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
            assignments[i].Column.Accept(this, writer);
            writer.Write(" = ");
            assignments[i].Value.Accept(this, writer);
        }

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

        expression.Left.Accept(this, writer);
        writer.Write(" = ");
        expression.Right.Accept(this, writer);
    }

    /// <inheritdoc />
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

            terms[i].Accept(this, writer);
        }
    }

    private void WriteWhere(SqlExpression where, SqlTextWriter writer)
    {
        writer.Write(" WHERE ");
        where.Accept(this, writer);
    }

    private void WriteList<TExpression>(ReadOnlySpan<TExpression> expressions, SqlTextWriter writer)
        where TExpression : SqlExpression
    {
        for (var i = 0; i < expressions.Length; i++)
        {
            WriteSeparator(i, writer);
            expressions[i].Accept(this, writer);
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
