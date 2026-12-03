using System;
using System.Text;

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
    public string QuoteIdentifier(string identifier)
    {
        ArgumentException.ThrowIfNullOrEmpty(identifier);

        return AppendIdentifier(new StringBuilder(identifier.Length + 2), identifier).ToString();
    }

    /// <inheritdoc />
    public string SelectById(EntityShape shape, PlaceholderStyle placeholders)
    {
        ArgumentNullException.ThrowIfNull(shape);

        var sql = new StringBuilder("SELECT ");

        for (var i = 0; i < shape.ColumnCount; i++)
        {
            AppendSeparator(sql, i);
            AppendIdentifier(sql, shape.ColumnAt(i));
        }

        sql.Append(" FROM ");
        AppendIdentifier(sql, shape.Table);
        AppendKeyPredicate(sql, shape, placeholders, firstParameter: 0);

        return sql.ToString();
    }

    /// <inheritdoc />
    public string Insert(EntityShape shape, PlaceholderStyle placeholders)
    {
        ArgumentNullException.ThrowIfNull(shape);

        var sql = new StringBuilder("INSERT INTO ");

        AppendIdentifier(sql, shape.Table);
        sql.Append(" (");

        for (var i = 0; i < shape.ColumnCount; i++)
        {
            AppendSeparator(sql, i);
            AppendIdentifier(sql, shape.ColumnAt(i));
        }

        sql.Append(") VALUES (");

        for (var i = 0; i < shape.ColumnCount; i++)
        {
            AppendSeparator(sql, i);
            placeholders.AppendPlaceholder(sql, i);
        }

        return sql.Append(')').ToString();
    }

    /// <inheritdoc />
    public string Update(EntityShape shape, ColumnSet changed, PlaceholderStyle placeholders)
    {
        ArgumentNullException.ThrowIfNull(shape);

        if (changed.IsEmpty)
        {
            throw new ArgumentException(
                "An UPDATE needs at least one changed column.",
                nameof(changed)
            );
        }

        var sql = new StringBuilder("UPDATE ");
        var parameter = 0;

        AppendIdentifier(sql, shape.Table);
        sql.Append(" SET ");

        foreach (var ordinal in changed)
        {
            if (ordinal >= shape.ColumnCount)
            {
                throw new ArgumentException(
                    $"Column ordinal {ordinal} is out of range for table '{shape.Table}' ({shape.ColumnCount} columns).",
                    nameof(changed)
                );
            }

            if (shape.KeyOrdinals.Contains(ordinal))
            {
                throw new ArgumentException(
                    $"Column ordinal {ordinal} is a key column of table '{shape.Table}'; a key is never updated.",
                    nameof(changed)
                );
            }

            AppendSeparator(sql, parameter);
            AppendIdentifier(sql, shape.ColumnAt(ordinal)).Append(" = ");
            placeholders.AppendPlaceholder(sql, parameter);
            parameter++;
        }

        AppendKeyPredicate(sql, shape, placeholders, firstParameter: parameter);

        return sql.ToString();
    }

    private static void AppendKeyPredicate(
        StringBuilder sql,
        EntityShape shape,
        PlaceholderStyle placeholders,
        int firstParameter
    )
    {
        var keys = shape.KeyOrdinals;

        sql.Append(" WHERE ");

        for (var i = 0; i < keys.Length; i++)
        {
            if (i > 0)
            {
                sql.Append(" AND ");
            }

            AppendIdentifier(sql, shape.ColumnAt(keys[i])).Append(" = ");
            placeholders.AppendPlaceholder(sql, firstParameter + i);
        }
    }

    /// <summary>
    /// Quotes an identifier. PostgreSQL identifiers cannot contain NUL, and a NUL would truncate the
    /// statement in drivers that pass it as a C string, so it is rejected instead of escaped.
    /// </summary>
    private static StringBuilder AppendIdentifier(StringBuilder sql, string identifier)
    {
        if (identifier.Contains('\0', StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "A PostgreSQL identifier cannot contain the NUL character.",
                nameof(identifier)
            );
        }

        sql.Append('"');

        foreach (var character in identifier)
        {
            if (character == '"')
            {
                sql.Append('"');
            }

            sql.Append(character);
        }

        return sql.Append('"');
    }

    private static void AppendSeparator(StringBuilder sql, int index)
    {
        if (index > 0)
        {
            sql.Append(", ");
        }
    }
}
