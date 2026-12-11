using System;

namespace Torpor.Sql;

/// <summary>
/// The name of a database type, optionally qualified by its schema: <c>order_status</c>, or
/// <c>billing</c> + <c>order_status</c> (a native enum, ADR-0021). Both parts are unquoted and exact
/// in case; a dialect quotes each part on its own. The name is spelled one way: <c>mood</c> and
/// <c>public.mood</c> are two names here, whatever the database resolves them to.
/// </summary>
/// <remarks><c>default(DatabaseTypeName)</c> names no type.</remarks>
public readonly record struct DatabaseTypeName
{
    private DatabaseTypeName(string? schema, string name)
    {
        Schema = schema;
        Name = name;
    }

    /// <summary>Gets the schema, unquoted; <see langword="null"/> when the type is not qualified.</summary>
    public string? Schema { get; }

    /// <summary>Gets the type name, unquoted, without its schema.</summary>
    public string Name { get; }

    /// <summary>Returns the name as the mapping spells it: <c>schema.name</c>, or <c>name</c>; not SQL.</summary>
    /// <returns>The text; empty for <c>default(DatabaseTypeName)</c>.</returns>
    public override string ToString() => Schema is null ? Name ?? "" : $"{Schema}.{Name}";

    /// <summary>Reads <c>name</c> or <c>schema.name</c>; the first dot separates the schema.</summary>
    /// <param name="text">The unquoted name, as an enum mapping declares it.</param>
    /// <returns>The type name.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="text"/> is blank, or has an empty part or more than one dot.
    /// </exception>
    public static DatabaseTypeName From(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);

        var parts = text.Split('.');

        if (parts.Length > 2 || Array.Exists(parts, string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException(
                $"'{text}' is not a type name: use name or schema.name, with no empty part.",
                nameof(text)
            );
        }

        return parts.Length == 1 ? new DatabaseTypeName(null, parts[0]) : new(parts[0], parts[1]);
    }

    /// <summary>Creates the name of a type in a schema, each part as it is, never parsed.</summary>
    /// <param name="schema">The schema, unquoted.</param>
    /// <param name="name">The type name, unquoted.</param>
    /// <returns>The qualified type name.</returns>
    /// <exception cref="ArgumentException">A part is null, empty or whitespace.</exception>
    public static DatabaseTypeName From(string schema, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return new DatabaseTypeName(schema, name);
    }
}
