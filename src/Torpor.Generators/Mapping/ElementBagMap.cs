using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping;

/// <summary>
/// An element collection bag (<c>Bag&lt;TElement&gt;</c>, ADR-0036): only strings and value types
/// so the incremental pipeline compares it by value.
/// </summary>
internal sealed record ElementBagMap(
    int Index,
    string Name,
    string FieldName,
    string ElementType,
    string ElementDisplay,
    bool ElementIsPublic,
    bool IsComponent,
    MappedTable Table,
    EquatableArray<string> KeyColumns,
    EquatableArray<MappedColumn> ElementColumns,
    string? TenantColumn,
    int BatchSize,
    bool OptimisticLock,
    SourceSpan? Call,
    bool ElementIsProviderType = false,
    bool TenantDeclared = false,
    bool LockDeclared = false
)
{
    /// <summary>The accessor name of a component leaf on the element struct.</summary>
    public string AccessorOf(MappedColumn column) => Name + column.Name;

    /// <summary>The accessors generated for this bag: its collection field, plus component leaf fields.</summary>
    public IEnumerable<string> AccessorNames =>
        IsComponent ? ElementColumns.Select(AccessorOf).Prepend(Name) : [Name];

    /// <summary>The ordinal table key used for collision checks (ADR-0036, TORP0192).</summary>
    public (string Schema, string Name) TableKey => (Table.Schema ?? "", Table.Name);
}
