using System;

namespace Torpor.Sql;

/// <summary>
/// The name of a table, optionally qualified by its schema: <c>enrollments</c>, or
/// <c>academic</c> + <c>enrollments</c>. Both parts are unquoted; a dialect quotes each part on its
/// own and joins them (<c>"academic"."enrollments"</c>).
/// </summary>
/// <remarks>
/// A part is never parsed: a dot inside <see cref="Name"/> or <see cref="Schema"/> is a character of
/// that identifier, so <c>TableName.From("a.b")</c> is one table whose name holds a dot (ADR-0002).
/// <c>default(TableName)</c> names no table; the shape and the statement factories reject it.
/// </remarks>
public readonly record struct TableName
{
    private TableName(string? schema, string name)
    {
        Schema = schema;
        Name = name;
    }

    /// <summary>Gets the schema, unquoted; <see langword="null"/> when the table is not qualified.</summary>
    public string? Schema { get; }

    /// <summary>Gets the table name, unquoted, without its schema.</summary>
    public string Name { get; }

    /// <summary>
    /// Returns the name for messages: <c>schema.name</c>, or <c>name</c>. It is unquoted, so it is
    /// not SQL; only a dialect writes a table.
    /// </summary>
    /// <returns>The readable name; empty for <c>default(TableName)</c>.</returns>
    public override string ToString() => Schema is null ? Name ?? "" : $"{Schema}.{Name}";

    /// <summary>Creates the name of a table that is not qualified by a schema.</summary>
    /// <param name="name">The table name, unquoted.</param>
    /// <returns>The table name.</returns>
    /// <exception cref="ArgumentException"><paramref name="name"/> is null, empty or whitespace.</exception>
    public static TableName From(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return new TableName(null, name);
    }

    /// <summary>Creates the name of a table in a schema.</summary>
    /// <param name="schema">The schema, unquoted.</param>
    /// <param name="name">The table name, unquoted.</param>
    /// <returns>The qualified table name.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="schema"/> or <paramref name="name"/> is null, empty or whitespace.
    /// </exception>
    public static TableName From(string schema, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return new TableName(schema, name);
    }

    /// <summary>Rejects <c>default(TableName)</c>, which no factory creates.</summary>
    internal static void ThrowIfDefault(TableName table, string parameter)
    {
        if (table.Name is null)
        {
            throw new ArgumentException(
                "default(TableName) names no table; create it with TableName.From.",
                parameter
            );
        }
    }
}
