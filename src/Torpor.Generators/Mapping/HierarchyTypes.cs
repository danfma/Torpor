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
)
{
    /// <summary>
    /// The discriminator as a column of the shape, so it is defined, read, bound and registered like
    /// any other: never NULL, and stored by its enum storage when it is an enum.
    /// </summary>
    public MappedColumn Column =>
        new(
            ColumnSource.Field,
            "Discriminator",
            "Discriminator",
            TypeQualified,
            TypeDisplay,
            ProviderType,
            NullHandling.None,
            ColumnName,
            EnumStorage is { } storage ? new EnumConversion(storage) : null,
            Getter,
            ValueIsPublic: true,
            ProviderIsText: ProviderType == "string"
        );
}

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
    SourceSpan? Call = null,
    long EnumValue = 0
);

/// <summary>A subclass collection whose cascade includes <c>DeleteOrphans</c> (for <c>TORP0136</c>).</summary>
internal sealed record OrphanDeletingCollection(string FieldName, SourceSpan? Call);

/// <summary>Resolved root metadata attached to a valid <see cref="SubclassMap"/> by <see cref="HierarchyResolver"/>.</summary>
internal sealed record HierarchyRoot(
    string EntityIdentity,
    string EntityDisplayName,
    string IdIdentity,
    MappedColumn IdColumn,
    EquatableArray<MappedColumn> IdColumns,
    TargetIdAccessor IdAccessor,
    bool IsTenantScoped,
    MemberMap? Tenant,
    string? Persistence,
    string? IdDisplay,
    EquatableArray<string> HierarchyColumnNames,
    EquatableArray<MappedColumn> LentColumns,
    EquatableArray<string> HierarchyUnlentColumns,
    EquatableArray<string> HierarchyReferences,
    EquatableArray<MemberMap> AncestorMembers,
    EquatableArray<CollectionMap> AncestorCollections,
    bool IsMutable,
    bool HasComponentId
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
    EquatableArray<OrphanDeletingCollection> OrphanDeletingCollections = default,
    string? ParentEntityIdentity = null,
    HierarchyRoot? Root = null,
    EquatableArray<ElementBagMap> ElementCollections = default
)
{
    public string CriteriaType => GeneratedCodeNames.CriteriaTypeOf(TypeStem);

    /// <summary>The many-to-one members declared on this subclass in declaration order.</summary>
    public IEnumerable<MemberMap> References =>
        Members.Where(member => member.IsReference).OrderBy(member => member.Reference!.Index);

    /// <summary>Whether this subclass declares any many-to-one reference.</summary>
    public bool HasReferences => Members.Any(member => member.IsReference);

    /// <summary>Whether this subclass declares any one-to-many collection.</summary>
    public bool HasCollections => Collections.Count > 0;

    /// <summary>Physical criteria columns contributed by this subclass's own members.</summary>
    public EquatableArray<CriteriaColumn> CriteriaColumns => CriteriaColumnsOf(Members);

    /// <summary>Physical criteria columns across the root, ancestors, and this subclass.</summary>
    public static EquatableArray<CriteriaColumn> CriteriaColumnsOf(IEnumerable<MemberMap> members)
    {
        var list = new List<CriteriaColumn>();
        var ordinal = 0;

        foreach (var member in members)
        {
            foreach (var column in member.Columns)
            {
                list.Add(CriteriaColumn.Of(new PhysicalColumn(member, column, ordinal++)));
            }
        }

        return EquatableArray.From(list);
    }

    /// <summary>
    /// What other mappings need to know to reference this subtype once attached to its hierarchy
    /// root; throws if called before hierarchy resolution.
    /// </summary>
    public ReferenceTarget AsTarget
    {
        get
        {
            var root = Root
                ?? throw new System.InvalidOperationException(
                    $"Subclass '{EntityDisplayName}' has no resolved root identity."
                );

            return new ReferenceTarget(
                EntityIdentity,
                EntityDisplayName,
                root.IdIdentity,
                root.IdColumn,
                root.IdColumns,
                root.IdAccessor,
                root.HierarchyReferences,
                EquatableArray.From(
                    InheritedAndDeclaredReferences(root)
                        .Select(member => new BackReferenceTarget(
                            member.FieldName,
                            member.Reference!.TargetIdentity,
                            member.Reference.IsComposite
                                ? member.Reference.KeyColumns
                                : EquatableArray.From([member.Columns[0].ColumnName]),
                            member.Reference.IsKeyOnly,
                            member.Reference.TargetType,
                            member.Reference.IdType,
                            member.Reference.IsNullable
                                ? member.FieldType
                                : member.Reference.IdType,
                            member.Reference.Facts,
                            member.Reference.TargetDisplay,
                            member.Reference.IdDisplay,
                            member.DeclaringType
                        ))
                ),
                root.IsTenantScoped,
                root.Tenant,
                root.HierarchyColumnNames,
                EquatableArray.From(
                    Collections
                        .Where(collection => collection.IsKeyOwning)
                        .Select(collection => collection.ChildIdentity)
                ),
                root.Persistence,
                root.LentColumns,
                root.HierarchyUnlentColumns,
                root.IdDisplay,
                root.EntityIdentity,
                root.EntityDisplayName,
                EquatableArray.From(AncestorIdentities.Prepend(EntityIdentity))
            );
        }
    }

    /// <summary>The references a row of the subtype writes: a collection may name any as its back-reference.</summary>
    private IEnumerable<MemberMap> InheritedAndDeclaredReferences(HierarchyRoot root) =>
        root.AncestorMembers.Where(member => member.IsReference).Concat(References);
}
