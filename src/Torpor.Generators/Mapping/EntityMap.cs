using System;
using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping;

/// <summary>
/// Everything the emitter needs about one mapping; only strings and value types, so the pipeline
/// compares it by value. <c>TypeStem</c> prefixes the generated types: the mapping name without its
/// <c>Mapping</c> suffix (<c>OrderMapping</c> gives <c>OrderSnapshot</c> and <c>OrderPersistence</c>).
/// The reader requires that suffix (TORP0011) and rejects namespaces that already declare one of the
/// generated names (TORP0012); the compiler keeps mapping names unique per namespace.
/// </summary>
internal sealed record EntityMap(
    string? Namespace,
    string MappingName,
    string TypeStem,
    string EntityType,
    string EntityDisplayName,
    string EntityName,
    string Table,
    EquatableArray<MemberMap> Members
)
{
    /// <summary>Accessor of the entity's parameterless constructor; no member may take its name.</summary>
    public const string ReservedAccessor = "Instantiate";

    /// <summary>Nested class of the persistence type that holds the <c>[UnsafeAccessor]</c> declarations.</summary>
    public const string AccessorsClass = "Accessors";

    /// <summary>Suffix every mapping name ends with; the rest of the name is the type stem.</summary>
    public const string MappingSuffix = "Mapping";

    public string SnapshotType => SnapshotTypeOf(TypeStem);

    public string PersistenceType => PersistenceTypeOf(TypeStem);

    /// <summary>The persistence type with its namespace, as other generated code names it.</summary>
    public string QualifiedPersistenceType => $"global::{NamespacePrefix}{PersistenceType}";

    /// <summary>The mapping with its namespace, unique per compilation.</summary>
    public string QualifiedMappingName => NamespacePrefix + MappingName;

    /// <summary>Columns in the ordinal order hydration reads them.</summary>
    public IEnumerable<ColumnMap> Columns => Members.SelectMany(member => member.Columns);

    private string NamespacePrefix => Namespace is null ? "" : Namespace + ".";

    /// <summary><c>OrderMapping</c> → <c>Order</c>; null when the name has no stem before the suffix.</summary>
    public static string? TypeStemOf(string mappingName) =>
        mappingName.Length > MappingSuffix.Length
        && mappingName.EndsWith(MappingSuffix, StringComparison.Ordinal)
            ? mappingName.Substring(0, mappingName.Length - MappingSuffix.Length)
            : null;

    public static string SnapshotTypeOf(string typeStem) => typeStem + "Snapshot";

    public static string PersistenceTypeOf(string typeStem) => typeStem + "Persistence";
}

internal enum MemberKind
{
    Id,
    Field,
    Property,
    Component,
}

/// <summary>
/// A mapped field of the entity. For a component, <see cref="Columns"/> lists the value object's
/// fields; otherwise it holds the field itself.
/// </summary>
internal sealed record MemberMap(
    MemberKind Kind,
    string Name,
    string DeclaringType,
    string FieldName,
    string FieldType,
    string FieldTypeDisplay,
    EquatableArray<ColumnMap> Columns
)
{
    /// <summary>The identifier is never compared for dirty checking.</summary>
    public bool IsIdentity => Kind == MemberKind.Id;

    public bool IsComponent => Kind == MemberKind.Component;

    public string AccessorName => Name;

    /// <summary>One accessor for the member, plus one per field of a component.</summary>
    public IEnumerable<string> AccessorNames =>
        IsComponent ? Columns.Select(AccessorOf).Prepend(AccessorName) : [AccessorName];

    /// <summary>How the member is named in <c>Verify()</c> messages.</summary>
    public string Description =>
        IsComponent ? $"field {FieldName} ({FieldTypeDisplay})" : Columns[0].Description;

    /// <summary>Accessor of a component field: <c>Total</c> + <c>Amount</c> gives <c>TotalAmount</c>.</summary>
    public string AccessorOf(ColumnMap column) => AccessorName + column.Name;

    /// <summary>How a component field is named in <c>Verify()</c> messages.</summary>
    public string DescriptionOf(ColumnMap column) => $"{FieldTypeDisplay}.{column.Description}";
}

/// <summary>Whether a column is read into a named field or into an auto-property's backing field.</summary>
internal enum ColumnSource
{
    Field,
    Property,
}

/// <summary>What hydration does when the column is NULL.</summary>
internal enum NullHandling
{
    /// <summary>A non-nullable value type: the read type rejects NULL by itself.</summary>
    None,

    /// <summary>A nullable field (<c>T?</c>, or a nullable-oblivious reference type): NULL becomes null.</summary>
    ReadAsNull,

    /// <summary>A non-nullable reference type: NULL throws a descriptive exception.</summary>
    Reject,
}

/// <summary>One database column and the field it is read into.</summary>
internal sealed record ColumnMap(
    ColumnSource Source,
    string Name,
    string FieldName,
    string FieldType,
    string FieldTypeDisplay,
    string ReadType,
    NullHandling NullHandling,
    string ColumnName,
    ColumnConversion? Conversion
)
{
    /// <summary>How the field is named in <c>Verify()</c> messages.</summary>
    public string Description =>
        Source == ColumnSource.Property
            ? $"auto-property {Name} ({FieldTypeDisplay})"
            : $"field {FieldName} ({FieldTypeDisplay})";
}

/// <summary>
/// A converter, with the domain and provider types it declares; the domain type may differ from the
/// field type in nullability only (an oblivious field is read as nullable).
/// </summary>
internal sealed record ColumnConversion(string Converter, string Domain, string Provider);

/// <summary>Result of reading one mapping: the map when it is valid, and its diagnostics.</summary>
internal sealed record MappingResult(
    EntityMap? Map,
    EquatableArray<PipelineDiagnostic> Diagnostics
);
