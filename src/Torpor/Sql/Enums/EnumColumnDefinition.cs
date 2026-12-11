using System;
using Torpor.Sql.Schema;

namespace Torpor.Sql.Enums;

/// <summary>
/// One enum column of a mapping as far as the database is concerned: where it lives and how it is
/// stored, with the values or labels the database must accept (ADR-0021, Decision 9). One sealed
/// type per way of storing it, each with its own data and its own DDL. The generated
/// <c>TorporMappings.AddTo</c> registers one per enum column with
/// <c>MappingCatalog.AddEnumColumn</c>; the generator computes every value, label and name at
/// compile time.
/// </summary>
/// <remarks>
/// <b>Binary contract with generated code:</b> before 1.0 any release may break the <c>Of</c>
/// factories of the variants, recorded as <c>feat!:</c>, and user assemblies are rebuilt. The node
/// set belongs to Torpor: the constructor is internal.
/// </remarks>
public abstract class EnumColumnDefinition
{
    internal EnumColumnDefinition(string? schema, string table, string column)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(table);
        ArgumentException.ThrowIfNullOrWhiteSpace(column);

        Table = schema is null ? TableName.From(table) : TableName.From(schema, table);
        Column = column;
    }

    /// <summary>Gets the table of the column.</summary>
    public TableName Table { get; }

    /// <summary>Gets the column, unquoted.</summary>
    public string Column { get; }

    /// <summary>Adds what this column needs to the DDL being planned.</summary>
    /// <param name="plan">The plan.</param>
    internal abstract void AddTo(EnumDdlPlan plan);

    /// <summary>Compares what keeps this column to its values with the database (ADR-0029).</summary>
    /// <param name="comparer">The comparison under way.</param>
    internal abstract void CompareWith(SchemaComparer comparer);
}
