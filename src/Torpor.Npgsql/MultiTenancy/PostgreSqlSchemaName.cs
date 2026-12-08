using System;
using System.Text;

namespace Torpor.Npgsql.MultiTenancy;

/// <summary>
/// The name of one PostgreSQL schema, exactly as the catalog stores it (case-sensitive, never
/// folded or trimmed). The default value is invalid.
/// </summary>
/// <remarks>
/// A name is always one identifier: dots, commas, quotes and SQL-shaped text are part of the name,
/// never separators. It comes from the application's trusted tenant registry, not from a caller.
/// </remarks>
public readonly record struct PostgreSqlSchemaName
{
    /// <summary>PostgreSQL's NAMEDATALEN - 1: a longer identifier is silently truncated.</summary>
    private const int MaximumUtf8Bytes = 63;

    private const string ReservedPrefix = "pg_";
    private const string SessionUserAlias = "$user";

    private readonly string? _value;

    private PostgreSqlSchemaName(string value) => _value = value;

    /// <summary>Gets the unquoted name.</summary>
    /// <exception cref="InvalidOperationException">This is the default value.</exception>
    public string Value =>
        _value
        ?? throw new InvalidOperationException(
            "A default PostgreSqlSchemaName is not a schema; create it with From."
        );

    /// <summary>
    /// Gets the name as one quoted identifier, every embedded quote doubled, for hand-written DDL
    /// and for <see cref="SearchPath"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">This is the default value.</exception>
    public string Quoted => $"\"{Value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

    /// <summary>
    /// Gets the search path of a tenant route: <c>pg_catalog</c>, this schema, then <c>pg_temp</c>
    /// explicitly last. Neither <c>public</c> nor <c>"$user"</c> is on it.
    /// </summary>
    /// <exception cref="InvalidOperationException">This is the default value.</exception>
    public string SearchPath => $"pg_catalog, {Quoted}, pg_temp";

    /// <summary>Returns the unquoted name, or a marker for the invalid default value.</summary>
    /// <returns>The text; it never throws, so a default value can be logged.</returns>
    public override string ToString() => _value ?? "(no schema)";

    /// <summary>Creates a schema name.</summary>
    /// <param name="value">The name as stored in <c>pg_namespace.nspname</c>, unquoted.</param>
    /// <returns>The schema name.</returns>
    /// <exception cref="ArgumentException">
    /// The name is blank, contains a NUL, is longer than 63 UTF-8 bytes, starts with the reserved
    /// <c>pg_</c> prefix, or is <c>$user</c> (which a search path expands to the session user even
    /// when quoted).
    /// </exception>
    public static PostgreSqlSchemaName From(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);

        if (value.Contains('\0', StringComparison.Ordinal))
        {
            throw new ArgumentException("A schema name cannot contain a NUL.", nameof(value));
        }

        if (Encoding.UTF8.GetByteCount(value) > MaximumUtf8Bytes)
        {
            throw new ArgumentException(
                $"A schema name cannot be longer than {MaximumUtf8Bytes} UTF-8 bytes: PostgreSQL would truncate it to another name.",
                nameof(value)
            );
        }

        if (
            value.StartsWith(ReservedPrefix, StringComparison.Ordinal)
            || string.Equals(value, SessionUserAlias, StringComparison.Ordinal)
        )
        {
            throw new ArgumentException(
                $"'{value}' cannot be a tenant schema: the pg_ prefix is reserved for system schemas and $user names the session user.",
                nameof(value)
            );
        }

        return new(value);
    }
}
