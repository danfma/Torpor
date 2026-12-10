using System;
using System.Collections.Generic;
using Torpor.Sql;

namespace Torpor.Mapping;

/// <summary>
/// One enum column of a mapping as far as the database is concerned: where it lives, how it is
/// stored, and the values or labels the database must accept. The generated <c>TorporMappings.AddTo</c>
/// registers one per enum column with <see cref="Torpor.Sessions.MappingCatalog.AddEnumColumn"/>, so an application
/// can read the DDL that enforces them (<see cref="Torpor.Sessions.MappingCatalog.EnumDdl"/>). The generator computes
/// every value, label and name at compile time (ADR-0021, Decision 9).
/// </summary>
/// <remarks>
/// <b>Binary contract with generated code:</b> before 1.0 any release may break these factories, recorded
/// as <c>feat!:</c>, and user assemblies are rebuilt.
/// </remarks>
public sealed class EnumColumnDefinition
{
    private readonly string[] _labels;
    private readonly long[] _values;

    private EnumColumnDefinition(
        EnumColumnKind kind,
        TableName table,
        string column,
        string name,
        string[] labels,
        long[] values
    )
    {
        Kind = kind;
        Table = table;
        Column = column;
        Name = name;
        _labels = labels;
        _values = values;
    }

    /// <summary>Gets how the column is stored.</summary>
    public EnumColumnKind Kind { get; }

    /// <summary>Gets the table of the column; for a native enum, the table that uses the type.</summary>
    public TableName Table { get; }

    /// <summary>Gets the column, unquoted.</summary>
    public string Column { get; }

    /// <summary>
    /// Gets the name of the check constraint, or, for a native enum, the type name as the mapping gave
    /// it: unquoted, optionally schema-qualified.
    /// </summary>
    public string Name { get; }

    /// <summary>Gets the stored names of the members, in declaration order; empty for an integer column.</summary>
    public IReadOnlyList<string> Labels => _labels;

    /// <summary>
    /// Gets the integers the column may hold: the declared values of a plain enum, ascending, or, for a
    /// flags enum, the single mask of every declared bit. Empty for text and native enums.
    /// </summary>
    public IReadOnlyList<long> Values => _values;

    /// <summary>Describes a text column: it may hold one of <paramref name="labels"/>.</summary>
    /// <param name="schema">The schema of the table, or null.</param>
    /// <param name="table">The table.</param>
    /// <param name="column">The column.</param>
    /// <param name="constraintName">The name of the check constraint.</param>
    /// <param name="labels">The stored names, in declaration order.</param>
    /// <returns>The definition.</returns>
    public static EnumColumnDefinition Text(
        string? schema,
        string table,
        string column,
        string constraintName,
        params string[] labels
    ) => Of(EnumColumnKind.Text, schema, table, column, constraintName, labels, []);

    /// <summary>Describes an integer column of a plain enum: it may hold one of <paramref name="values"/>.</summary>
    /// <param name="schema">The schema of the table, or null.</param>
    /// <param name="table">The table.</param>
    /// <param name="column">The column.</param>
    /// <param name="constraintName">The name of the check constraint.</param>
    /// <param name="values">The declared values, ascending.</param>
    /// <returns>The definition.</returns>
    public static EnumColumnDefinition Numeric(
        string? schema,
        string table,
        string column,
        string constraintName,
        params long[] values
    ) => Of(EnumColumnKind.Numeric, schema, table, column, constraintName, [], values);

    /// <summary>Describes an integer column of a <c>[Flags]</c> enum: it may hold only bits of <paramref name="mask"/>.</summary>
    /// <param name="schema">The schema of the table, or null.</param>
    /// <param name="table">The table.</param>
    /// <param name="column">The column.</param>
    /// <param name="constraintName">The name of the check constraint.</param>
    /// <param name="mask">The bitwise OR of every declared value.</param>
    /// <returns>The definition.</returns>
    public static EnumColumnDefinition Flags(
        string? schema,
        string table,
        string column,
        string constraintName,
        long mask
    ) => Of(EnumColumnKind.Flags, schema, table, column, constraintName, [], [mask]);

    /// <summary>Describes a column of a native enum type with the given labels.</summary>
    /// <param name="schema">The schema of the table, or null.</param>
    /// <param name="table">The table.</param>
    /// <param name="column">The column.</param>
    /// <param name="typeName">The type name as the mapping gave it: unquoted, optionally schema-qualified.</param>
    /// <param name="labels">The labels, in declaration order.</param>
    /// <returns>The definition.</returns>
    public static EnumColumnDefinition Native(
        string? schema,
        string table,
        string column,
        string typeName,
        params string[] labels
    ) => Of(EnumColumnKind.Native, schema, table, column, typeName, labels, []);

    private static EnumColumnDefinition Of(
        EnumColumnKind kind,
        string? schema,
        string table,
        string column,
        string name,
        string[] labels,
        long[] values
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(table);
        ArgumentException.ThrowIfNullOrWhiteSpace(column);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(labels);
        ArgumentNullException.ThrowIfNull(values);

        var tableName = schema is null ? TableName.From(table) : TableName.From(schema, table);

        return new EnumColumnDefinition(kind, tableName, column, name, [.. labels], [.. values]);
    }
}
