using System;
using System.Collections.Generic;
using Torpor.Sql.Schema;
using Torpor.Sql.Syntax;

namespace Torpor.Sql.Enums;

/// <summary>
/// An enum stored as a native database enum: the type constrains the column, so the DDL is the type
/// itself, once however many columns use it.
/// </summary>
public sealed class NativeEnumColumn : EnumColumnDefinition
{
    private readonly string[] _labels;

    private NativeEnumColumn(
        string? schema,
        string table,
        string column,
        DatabaseTypeName type,
        string[] labels
    )
        : base(schema, table, column)
    {
        Type = type;
        _labels = labels;
    }

    /// <summary>Gets the type, as the mapping spelled it.</summary>
    public DatabaseTypeName Type { get; }

    /// <summary>Gets the labels, in declaration order; at least one.</summary>
    public IReadOnlyList<string> Labels => _labels;

    /// <summary>Describes a column of a native enum type.</summary>
    /// <param name="schema">The schema of the table, or null.</param>
    /// <param name="table">The table that uses the type.</param>
    /// <param name="column">The column that uses the type.</param>
    /// <param name="typeName">The type name: unquoted, optionally schema-qualified.</param>
    /// <param name="labels">The labels, in declaration order; at least one.</param>
    /// <returns>The definition.</returns>
    /// <exception cref="ArgumentException">A name is blank or <paramref name="typeName"/> is not a type name, or <paramref name="labels"/> is empty.</exception>
    public static NativeEnumColumn Of(
        string? schema,
        string table,
        string column,
        string typeName,
        params string[] labels
    )
    {
        ArgumentNullException.ThrowIfNull(labels);

        return new NativeEnumColumn(
            schema,
            table,
            column,
            DatabaseTypeName.From(typeName),
            EnumLabels.Checked(labels, nameof(labels))
        );
    }

    internal override void AddTo(EnumDdlPlan plan) => plan.AddType(Type, _labels);

    internal override void CompareWith(SchemaComparer comparer) => comparer.CompareNativeEnum(this);
}
