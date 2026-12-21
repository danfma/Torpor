using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Mapping.Enums;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping;

/// <summary>The discriminator column value category supported by TPH inheritance (ADR-0034).</summary>
internal enum DiscriminatorKind
{
    String,
    Int32,
    Char,
    Enum,
}

/// <summary>
/// Symbol-free, Location-free specification of a root mapping's persistence-only discriminator
/// column (ADR-0034).
/// </summary>
internal sealed record DiscriminatorSpec(
    string ColumnName,
    DiscriminatorKind Kind,
    string TypeIdentity,
    string TypeQualified,
    string TypeDisplay,
    string ProviderType,
    TypedGetter Getter,
    EnumStorage? EnumStorage = null
);

/// <summary>
/// Symbol-free, Location-free specification of a concrete entity's compile-time constant
/// discriminator value (ADR-0034).
/// </summary>
internal sealed record DiscriminatorValueSpec(
    string ValueTypeIdentity,
    string ValueTypeDisplay,
    string ConstantKey,
    string Display,
    string LiteralExpression,
    SourceSpan? Call = null
);

/// <summary>
/// Everything read from one <c>SubclassMapping&lt;TSub&gt;</c>; contains only strings, primitives,
/// enums, spans, and <see cref="EquatableArray{T}"/> so incremental caching compares it by value.
/// </summary>
internal sealed record SubclassMap(
    string? Namespace,
    string MappingName,
    string TypeStem,
    string EntityType,
    string EntityDisplayName,
    string EntityName,
    string MappingMetadataName,
    string EntityIdentity,
    bool IsAbstract,
    EquatableArray<string> AncestorIdentities,
    DiscriminatorValueSpec? DiscriminatorValue,
    EquatableArray<MemberMap> Members,
    EquatableArray<CollectionMap> Collections,
    bool EntityIsPublic,
    bool MappingIsPublic,
    string? RootEntityIdentity = null,
    string? RootEntityDisplayName = null,
    string? ParentEntityIdentity = null,
    string? RootIdIdentity = null,
    MappedColumn? RootIdColumn = null,
    EquatableArray<MappedColumn> RootIdColumns = default,
    TargetIdAccessor? RootIdAccessor = null,
    bool IsTenantScoped = false,
    MemberMap? RootTenant = null,
    string? RootPersistence = null,
    string? RootIdDisplay = null,
    EquatableArray<string> HierarchyColumnNames = default,
    EquatableArray<MappedColumn> RootLentColumns = default,
    EquatableArray<string> HierarchyUnlentColumns = default
)
{
    /// <summary>The many-to-one members declared on this subclass in declaration order.</summary>
    public IEnumerable<MemberMap> References =>
        Members.Where(member => member.IsReference).OrderBy(member => member.Reference!.Index);

    /// <summary>Whether this subclass declares any many-to-one reference.</summary>
    public bool HasReferences => Members.Any(member => member.IsReference);

    /// <summary>Whether this subclass declares any one-to-many collection.</summary>
    public bool HasCollections => Collections.Count > 0;

    /// <summary>
    /// What other mappings need to know to reference this subtype once attached to its hierarchy
    /// root; throws if called before hierarchy resolution.
    /// </summary>
    public ReferenceTarget AsTarget =>
        new(
            EntityIdentity,
            EntityDisplayName,
            RootIdIdentity
                ?? throw new System.InvalidOperationException(
                    $"Subclass '{EntityDisplayName}' has no resolved root identity."
                ),
            RootIdColumn!,
            RootIdColumns,
            RootIdAccessor!,
            EquatableArray.From(References.Select(member => member.Reference!.TargetIdentity)),
            EquatableArray.From(
                References.Select(member => new BackReferenceTarget(
                    member.FieldName,
                    member.Reference!.TargetIdentity,
                    member.Reference.IsComposite
                        ? member.Reference.KeyColumns
                        : EquatableArray.From([member.Columns[0].ColumnName]),
                    member.Reference.IsKeyOnly,
                    member.Reference.TargetType,
                    member.Reference.IdType,
                    member.Reference.IsNullable ? member.FieldType : member.Reference.IdType,
                    member.Reference.Facts,
                    member.Reference.TargetDisplay,
                    member.Reference.IdDisplay
                ))
            ),
            IsTenantScoped,
            RootTenant,
            HierarchyColumnNames,
            EquatableArray.From(
                Collections
                    .Where(collection => collection.IsKeyOwning)
                    .Select(collection => collection.ChildIdentity)
            ),
            RootPersistence,
            RootLentColumns,
            HierarchyUnlentColumns,
            RootIdDisplay,
            RootEntityIdentity,
            RootEntityDisplayName
        );
}
