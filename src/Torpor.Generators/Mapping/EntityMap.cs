using System;
using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Emission;
using Torpor.Generators.Mapping.Enums;
using Torpor.Generators.Pipeline;
using Torpor.Layout;

namespace Torpor.Generators.Mapping;

/// <summary>
/// Everything the emitter needs about one mapping; only strings and value types, so the pipeline
/// compares it by value. <c>MappingMetadataName</c> is the CLR name of the mapping (no keyword
/// escapes) and <c>EntityIdentity</c> a key equal for entities that are one CLR type.
/// <c>TypeStem</c> prefixes the generated types: the mapping name without its <c>Mapping</c> suffix
/// (<c>OrderMapping</c> gives <c>OrderSnapshot</c> and <c>OrderPersistence</c>).
/// The reader requires that suffix (TORP0011) and rejects namespaces that already declare one of the
/// generated names (TORP0012); the compiler keeps mapping names unique per namespace.
/// <c>IsMutable</c> is <see langword="false"/> for an entity mapped <c>Mutable(false)</c> (ADR-0032,
/// Decision 7), whose persistence keeps no snapshot and never updates it.
/// </summary>
internal sealed record EntityMap(
    string? Namespace,
    string MappingName,
    string TypeStem,
    string EntityType,
    string EntityDisplayName,
    string EntityName,
    string MappingMetadataName,
    string EntityIdentity,
    MappedTable Table,
    EquatableArray<MemberMap> Members,
    string IdIdentity,
    EquatableArray<CollectionMap> Collections,
    bool EntityIsPublic,
    bool MappingIsPublic,
    bool IsMutable = true,
    DiscriminatorSpec? Discriminator = null,
    DiscriminatorValueSpec? DiscriminatorValue = null,
    EquatableArray<string> SubclassIdentities = default,
    EquatableArray<string> HierarchyColumnNames = default,
    EquatableArray<string> HierarchyUnlentColumns = default,
    EquatableArray<string> HierarchyReferences = default,
    EquatableArray<ElementBagMap> ElementCollections = default,
    EquatableArray<ManyToManyMap> ManyToMany = default,
    HierarchyModel? Hierarchy = null,
    bool IsHierarchyComplete = false
)
{
    /// <summary>Suffix every mapping name ends with; the rest of the name is the type stem.</summary>
    public const string MappingSuffix = "Mapping";

    /// <summary>Whether this mapping is the root of a table-per-hierarchy inheritance tree.</summary>
    public bool IsTph => Discriminator is not null;

    /// <summary>
    /// Whether code is generated for the mapping. A table-per-hierarchy root has none when its
    /// hierarchy was never laid out, for one of two reasons: it is one of two mappings of an entity
    /// (TORP0023), or a subtype was lost to an error, and half a hierarchy is never generated.
    /// </summary>
    public bool HasPersistence => Discriminator is null || Hierarchy is not null;

    /// <summary>Every member the persistence reads and writes: the root's, then those of its subtypes.</summary>
    public IEnumerable<MemberMap> AllMembers =>
        Hierarchy is null
            ? Members
            : Members.Concat(Hierarchy.SubtypeMembers.Select(member => member.Member));

    /// <summary>Every element collection the persistence loads: the root's, then those of its subtypes.</summary>
    public IEnumerable<ElementBagMap> AllElementCollections =>
        Hierarchy is null
            ? ElementCollections
            : Hierarchy.ElementCollections.Select(element => element.Bag);

    /// <summary>
    /// The columns of the shape in shape order: those of <see cref="Columns"/> alone for a flat
    /// mapping, followed by the discriminator and the subtypes' columns for a hierarchy.
    /// </summary>
    public IEnumerable<MappedColumn> ShapeColumns =>
        Hierarchy is null ? Columns : Hierarchy.ShapeColumns(Discriminator!.Column);

    public string SnapshotType => GeneratedCodeNames.SnapshotTypeOf(TypeStem);

    public string PersistenceType => GeneratedCodeNames.PersistenceTypeOf(TypeStem);

    public string CriteriaType => GeneratedCodeNames.CriteriaTypeOf(TypeStem);

    public string AssociationsType => GeneratedCodeNames.AssociationsTypeOf(TypeStem);

    /// <summary>The persistence type with its namespace, as other generated code names it.</summary>
    public string QualifiedPersistenceType =>
        GeneratedCodeNames.Qualified(Namespace, PersistenceType);

    /// <summary>The criteria columns type with its namespace, as other generated code names it.</summary>
    public string QualifiedCriteriaType => GeneratedCodeNames.Qualified(Namespace, CriteriaType);

    /// <summary>The snapshot type with its namespace, as other generated code names it.</summary>
    public string QualifiedSnapshotType => GeneratedCodeNames.Qualified(Namespace, SnapshotType);

    /// <summary>The identifier member; the reader requires exactly one (TORP0004).</summary>
    public MemberMap Identity => Members.First(member => member.IsIdentity);

    /// <summary>Whether a public repository may expose the mapped identifier's value type.</summary>
    public bool IdentifierIsPublic =>
        Identity.IsComponent
            ? Identity.TypeIsPublic && Identity.Columns.All(column => column.ValueIsPublic)
            : Identity.Columns[0].ValueIsPublic;

    /// <summary>Whether the generated columns class may expose every mapped value type.</summary>
    public bool CriteriaIsPublic =>
        MappingIsPublic
        && EntityIsPublic
        && IdentifierIsPublic
        && Columns.All(column => column.ValueIsPublic);

    /// <summary>Whether the generated associations class may expose every collection's child type.</summary>
    public bool AssociationsArePublic =>
        MappingIsPublic
        && EntityIsPublic
        && Collections.All(collection => collection.ChildIsPublic)
        && ElementCollections.All(collection => collection.ElementIsPublic)
        && ManyToMany.All(collection => collection.TargetIsPublic)
        && LoadableReferences.All(member => member.Reference!.TargetIsPublic);

    /// <summary>
    /// Every physical column a query can name, in physical ordinal order, derived from this
    /// value-equal mapping. A null descriptor means the column exists but is not comparable.
    /// </summary>
    public EquatableArray<CriteriaColumn> CriteriaColumns =>
        EquatableArray.From(PhysicalColumns.Select(CriteriaColumn.Of));

    /// <summary>The many-to-one members, ordered by their reference index, which is declaration order (ADR-0008).</summary>
    public IEnumerable<MemberMap> References =>
        Members.Where(member => member.IsReference).OrderBy(member => member.Reference!.Index);

    /// <summary>Whether the entity references another one, so its persistence depends on the other mappings.</summary>
    public bool HasReferences => Members.Any(member => member.IsReference);

    /// <summary>Whether the entity owns collections, whose children and back-references only the other mappings know.</summary>
    public bool HasCollections => Collections.Count > 0;

    /// <summary>The references an association descriptor can name: a key-only member has none (ADR-0022, Decision 3).</summary>
    public IEnumerable<MemberMap> LoadableReferences =>
        References.Where(member => !member.Reference!.IsKeyOnly);

    /// <summary>The version member (ADR-0010, ADR-0016), or <see langword="null"/> for an unversioned entity.</summary>
    public MemberMap? Version => Members.FirstOrDefault(member => member.IsVersion);

    public MemberMap? Tenant => Members.FirstOrDefault(member => member.IsTenant);

    /// <summary>What other mappings need to know to reference this entity (ADR-0008, Decision 1).</summary>
    public ReferenceTarget AsTarget =>
        new(
            EntityIdentity,
            EntityDisplayName,
            IdIdentity,
            Identity.Columns[0],
            Identity.Columns,
            new TargetIdAccessor(Identity.DeclaringType, Identity.FieldName, Identity.FieldType),
            IsTph && HierarchyReferences.Count > 0
                ? HierarchyReferences
                : EquatableArray.From(
                    References.Select(member => member.Reference!.TargetIdentity)
                ),
            EquatableArray.From(References.Select(BackReferenceTarget.Of)),
            Tenant is not null,
            Tenant,
            IsTph && HierarchyColumnNames.Count > 0
                ? HierarchyColumnNames
                : EquatableArray.From(Columns.Select(column => column.ColumnName)),
            EquatableArray.From(
                Collections
                    .Where(collection => collection.IsKeyOwning)
                    .Select(collection => collection.ChildIdentity)
            ),
            QualifiedPersistenceType,
            LentColumns,
            IsTph && HierarchyUnlentColumns.Count > 0 ? HierarchyUnlentColumns : UnlentColumns,
            Identity.FieldTypeDisplay,
            IsTph ? EntityIdentity : null,
            IsTph ? EntityDisplayName : null
        );

    /// <summary>
    /// The columns a key-owning collection's composite key may share with this entity as its child
    /// (ADR-0026, Decision 4): the leaves of its key, the one member that lends its columns.
    /// </summary>
    private EquatableArray<MappedColumn> LentColumns =>
        EquatableArray.From(
            Members.Where(member => member.LendsItsColumns).SelectMany(member => member.Columns)
        );

    /// <summary>The columns of this entity's members that a composite key could name but may not share (TORP0117).</summary>
    private EquatableArray<string> UnlentColumns =>
        EquatableArray.From(
            Members
                .Where(member => member.RefusesToLend)
                .SelectMany(member => member.Columns)
                .Select(column => column.ColumnName)
        );

    /// <summary>What the per-assembly registry needs to register this mapping.</summary>
    public RegistryEntry RegistryEntry =>
        new(
            QualifiedMappingName,
            MappingMetadataName,
            QualifiedPersistenceType,
            EntityType,
            EntityIdentity,
            Identity.FieldType,
            QualifiedSnapshotType,
            EquatableArray.From(ValueConversions),
            EquatableArray.From(ComponentTypes),
            EquatableArray.From(RegistrationStatements),
            HasPersistence,
            EquatableArray.From(SubclassRegistrations)
        );

    /// <summary>
    /// The subclasses <c>AddTo</c> registers: every one a row can be of. An abstract class with
    /// nothing concrete below it has no row to select, so it is left out.
    /// </summary>
    private IEnumerable<SubclassRegistration> SubclassRegistrations =>
        Hierarchy
            ?.Subtypes.Where(subtype => subtype.HasRows)
            .Select(subtype => SubclassRegistration.Of(subtype, Discriminator!.Column))
        ?? [];

    /// <summary>The mapping with its namespace, unique per compilation.</summary>
    public string QualifiedMappingName => NamespacePrefix + MappingName;

    /// <summary>
    /// The value conversions this mapping contributes to <c>AddTo</c>: one per distinct (domain
    /// type, provider type, converter) triple of its columns, component columns included, never a
    /// provider type.
    /// </summary>
    public IEnumerable<ValueConversionEntry> ValueConversions =>
        ShapeColumns
            .Concat(AllElementCollections.SelectMany(bag => bag.ElementColumns))
            .Select(column => column.Conversion)
            .OfType<ColumnConversion>()
            .Where(conversion => conversion.Registration != DomainRegistration.None)
            .Select(conversion => new ValueConversionEntry(
                conversion.Registration,
                conversion.Domain,
                conversion.Provider,
                conversion.Converter
            ))
            .Distinct();

    /// <summary>The distinct enum storages of this mapping's columns, each of which has a generated converter.</summary>
    public IEnumerable<EnumStorage> EnumStorages =>
        ShapeColumns
            .Concat(AllElementCollections.SelectMany(bag => bag.ElementColumns))
            .Select(column => column.Conversion)
            .OfType<EnumConversion>()
            .Select(c => c.Storage)
            .Distinct();

    /// <summary>
    /// The statements of <c>AddTo</c> that the conversions of this mapping's columns write for
    /// themselves, each once: an enum's storage and its column's DDL (ADR-0021, Decision 9), a JSON
    /// document's metadata (ADR-0027).
    /// </summary>
    public IEnumerable<string> RegistrationStatements =>
        ShapeColumns
            .SelectMany(column =>
                column.Conversion?.RegistrationStatements(Table, column.ColumnName) ?? []
            )
            .Concat(
                AllElementCollections.SelectMany(bag =>
                    bag.ElementColumns.SelectMany(column =>
                        column.Conversion?.RegistrationStatements(bag.Table, column.ColumnName)
                        ?? []
                    )
                )
            )
            .Distinct();

    /// <summary>The component types of this mapping, each once, never a provider type.</summary>
    public IEnumerable<string> ComponentTypes =>
        AllMembers
            .Where(member => member.IsComponent && !member.IsProviderType)
            .Select(member => member.FieldType)
            .Concat(
                AllElementCollections
                    .Where(bag => bag.IsComponent && !bag.ElementIsProviderType)
                    .Select(bag => bag.ElementType)
            )
            .Distinct();

    /// <summary>Columns in the ordinal order hydration reads them.</summary>
    public IEnumerable<MappedColumn> Columns => Members.SelectMany(member => member.Columns);

    /// <summary>The authoritative physical shape ordinal of a member's first column.</summary>
    public int PhysicalOrdinalOf(MemberMap member) =>
        Members.TakeWhile(previous => previous != member).Sum(previous => previous.Columns.Count);

    public IEnumerable<PhysicalColumn> PhysicalColumns =>
        Members.SelectMany(member =>
            member.Columns.Select(
                (column, index) =>
                    new PhysicalColumn(member, column, PhysicalOrdinalOf(member) + index)
            )
        );

    private string NamespacePrefix => Namespace is null ? "" : Namespace + ".";

    /// <summary><c>OrderMapping</c> → <c>Order</c>; null when the name has no stem before the suffix.</summary>
    public static string? TypeStemOf(string mappingName) =>
        mappingName.Length > MappingSuffix.Length
        && mappingName.EndsWith(MappingSuffix, StringComparison.Ordinal)
            ? mappingName.Substring(0, mappingName.Length - MappingSuffix.Length)
            : null;
}

/// <summary>
/// The table of a mapping: the name passed to <c>Table</c> and the schema passed to <c>Schema</c>,
/// if any. Neither is parsed: a dot is a character of the part it is in (ADR-0002).
/// </summary>
internal sealed record MappedTable(string? Schema, string Name)
{
    /// <summary>How the table is named in the messages of generated code: <c>schema.name</c>, or <c>name</c>.</summary>
    public string Display => Schema is null ? Name : $"{Schema}.{Name}";
}

internal enum MemberKind
{
    Id,
    Field,
    Property,
    Version,
    GeneratedVersion,
    Tenant,
    Component,
    ComponentId,
    Reference,
}

/// <summary>
/// A mapped field of the entity. For a component, <see cref="Columns"/> lists the value object's
/// fields; otherwise it holds the field itself. <see cref="IsProviderType"/> marks a component
/// whose type is a provider type (<c>TimeSpan</c> mapped field by field), which <c>AddTo</c> never
/// marks, as it never registers a converter of one (ADR-0006, Decision 5).
/// </summary>
internal sealed record MemberMap(
    MemberKind Kind,
    string Name,
    string DeclaringType,
    string FieldName,
    string FieldType,
    string FieldTypeDisplay,
    EquatableArray<MappedColumn> Columns,
    bool IsProviderType = false,
    ReferenceMap? Reference = null,
    bool TypeIsPublic = true
)
{
    /// <summary>The identifier is never compared for dirty checking.</summary>
    public bool IsIdentity => Kind is MemberKind.Id or MemberKind.ComponentId;

    /// <summary>A counter or a database-generated version (ADR-0010, ADR-0016).</summary>
    public bool IsVersion => Kind is MemberKind.Version or MemberKind.GeneratedVersion;

    /// <summary>A version the database sets and Torpor only checks and reads back (ADR-0016).</summary>
    public bool IsGeneratedVersion => Kind == MemberKind.GeneratedVersion;

    public bool IsTenant => Kind == MemberKind.Tenant;

    public bool IsComponent => Kind is MemberKind.Component or MemberKind.ComponentId;

    public bool IsReference => Kind == MemberKind.Reference;

    /// <summary>
    /// Whether a composite reference or a key-owning collection's composite key may share this
    /// member's columns (ADR-0026, Decision 3): it writes them, and the other only reads them. The one
    /// rule of sharing: only the entity's own key lends, because a key never changes while tracked,
    /// so no UPDATE can write the shared column without the key that reads it (coordinator decision,
    /// 2026-12-11). A plain field or a version would (TORP0117); the tenant of column isolation and
    /// a reference lend nothing (TORP0006).
    /// </summary>
    public bool LendsItsColumns => IsIdentity;

    /// <summary>A member whose column a composite key could name but may not share (TORP0117): a plain field, a component or a version.</summary>
    public bool RefusesToLend => !IsIdentity && !IsReference && !IsTenant;

    public string AccessorName => Name;

    /// <summary>
    /// The type of the member's property in the snapshot struct. A component or a reference keeps
    /// its own value (a component leaf is never a JSON document, TORP0120); a scalar's single column
    /// decides it, so a JSON document keeps its <c>JsonbSnapshot</c> UTF-8 bytes.
    /// </summary>
    public string SnapshotType =>
        IsComponent || IsReference ? FieldType : Columns[0].SnapshotType(FieldType);

    /// <summary>One accessor for the member, plus one per field of a component and one for the key of a reference.</summary>
    public IEnumerable<string> AccessorNames =>
        ComponentAccessorNames.Concat(ReferenceAccessorNames).Prepend(AccessorName);

    /// <summary>The accessors of a reference: its written key, its target's identifier and the constructor of a probe target, then those of a composite key's leaves.</summary>
    public IEnumerable<string> ReferenceAccessorNames =>
        IsReference
            ?
            [
                Name + GeneratedCodeNames.ReferenceKey,
                Name + GeneratedCodeNames.ReferenceTargetId,
                Name + GeneratedCodeNames.ReferenceReadKey,
                Name + GeneratedCodeNames.ReferenceWriteTarget,
                .. CompositeAccessorNames,
            ]
            : [];

    /// <summary>
    /// The accessors of a composite reference's leaves (ADR-0026), known once the resolution named the
    /// leaves after the target's key: one per leaf, the written reader of each own leaf, and the
    /// checked written key when a leaf is shared. Empty before the resolution and for other members.
    /// </summary>
    public IEnumerable<string> CompositeAccessorNames =>
        Reference is { IsComposite: true } reference
            ? reference
                .Leaves.Select(leaf => Name + leaf.Name)
                .Concat(
                    reference
                        .Leaves.Where(leaf => !leaf.IsShared)
                        .Select(leaf => Name + leaf.Name + GeneratedCodeNames.ReferenceWrittenLeaf)
                )
                .Concat(
                    reference.Leaves.Any(leaf => leaf.IsShared)
                        ? [Name + GeneratedCodeNames.ReferenceWrittenKey]
                        : []
                )
            : [];

    /// <summary>The accessors of a component's fields (<c>TotalAmount</c>); empty for other members.</summary>
    public IEnumerable<string> ComponentAccessorNames =>
        IsComponent ? Columns.Select(AccessorOf) : [];

    /// <summary>How the member is named in <c>Verify()</c> messages.</summary>
    public string Description =>
        IsComponent || IsReference
            ? $"field {FieldName} ({FieldTypeDisplay})"
            : Columns[0].Description;

    /// <summary>Accessor of a component field: <c>Total</c> + <c>Amount</c> gives <c>TotalAmount</c>.</summary>
    public string AccessorOf(MappedColumn column) => AccessorName + column.Name;

    /// <summary>The descriptor name, based on the mapped field rather than its SQL column.</summary>
    public string CriteriaNameOf(MappedColumn column) =>
        IsComponent || Reference is { IsComposite: true }
            ? AccessorOf(column)
            : Name + (IsReference ? "Id" : "");

    /// <summary>How a component field is named in <c>Verify()</c> messages.</summary>
    public string DescriptionOf(MappedColumn column) => $"{FieldTypeDisplay}.{column.Description}";
}

/// <summary>
/// A many-to-one reference of a mapping, as the reader found it: its <see cref="Index"/> among the
/// mapping's references, the target and its identifier type (identities compare CLR types, display
/// strings are for messages), whether it is nullable, whether the member holds only the key
/// (<c>.KeyOnly()</c>, ADR-0022), and, for a full reference, what the reader recorded of the target and
/// the key (<see cref="Facts"/>) and, once the resolution closed the domain's reference type over them,
/// the names of that type and its states (<see cref="States"/>). <see cref="Call"/> locates the diagnostics of the resolution (TORP0028, TORP0029,
/// TORP0031); <see cref="TargetId"/> is what that resolution learns of the target's identifier field. The index is the position of the reference in declaration order, and the one place
/// that order lives: the edge of the persistence's associations and the descriptor of the
/// association both follow it.
/// </summary>
internal sealed record ReferenceMap(
    int Index,
    string TargetType,
    string TargetIdentity,
    string TargetDisplay,
    string IdType,
    string IdIdentity,
    string IdDisplay,
    bool IdIsValueType,
    bool IsNullable,
    bool TargetIsPublic,
    bool IsKeyOnly,
    ReferenceFacts? Facts,
    SourceSpan? Call,
    ReferenceStates? States = null,
    TargetIdAccessor? TargetId = null,
    MemberMap? TargetTenant = null,
    string? TargetPersistence = null,
    EquatableArray<string> KeyColumns = default,
    EquatableArray<string> SharedColumns = default,
    EquatableArray<ReferenceLeaf> Leaves = default,
    bool TargetIsHierarchyType = false
)
{
    /// <summary>Whether the reference names several foreign key columns, one per leaf of a composite key (ADR-0026).</summary>
    public bool IsComposite => KeyColumns.Count > 1;
}

/// <summary>
/// One leaf of a composite reference's key (ADR-0026): the target's leaf name, the column that holds
/// it, typed as the target's leaf, and whether another member of the entity writes that column
/// (shared), so the reference only reads it.
/// </summary>
internal sealed record ReferenceLeaf(string Name, MappedColumn Column, bool IsShared);

/// <summary>
/// The domain's reference type closed over one association, as generated code names it (ADR-0022,
/// Decision 2): the reference, its loaded and key-only states and the property that reads each one's
/// content. Strings only, so the pipeline compares it by value.
/// </summary>
/// <param name="ReferenceType">The closed reference type, <c>Reference&lt;Customer, CustomerId&gt;</c>.</param>
/// <param name="LoadedType">The closed loaded state, <c>Loaded&lt;Customer&gt;</c>.</param>
/// <param name="LoadedProperty">The property of the loaded state that reads the target.</param>
/// <param name="UnloadedType">The closed key-only state, <c>Unloaded&lt;CustomerId&gt;</c>.</param>
/// <param name="UnloadedProperty">The property of the key-only state that reads the key.</param>
internal sealed record ReferenceStates(
    string ReferenceType,
    string LoadedType,
    string LoadedProperty,
    string UnloadedType,
    string UnloadedProperty
);

/// <summary>
/// Where the identifier of a target entity lives, so another persistence can read it through an
/// <c>[UnsafeAccessor]</c>: the class that declares the field, its name and its type.
/// </summary>
internal sealed record TargetIdAccessor(string DeclaringType, string FieldName, string FieldType);

/// <summary>
/// What a mapping that references an entity needs to know about it: the entity, its identifier type
/// and key column (to convert the foreign key the way the target converts its key) and the entities
/// it references in turn (to find cycles), its column names (a key-owning collection's key must not be
/// one, ADR-0019) and the children of its key-owning collections (one owner per child, and ranks). Only strings and value types, so the pipeline compares it by value.
/// </summary>
internal sealed record ReferenceTarget(
    string Identity,
    string Display,
    string IdIdentity,
    MappedColumn IdColumn,
    EquatableArray<MappedColumn> IdColumns,
    TargetIdAccessor IdAccessor,
    EquatableArray<string> References,
    EquatableArray<BackReferenceTarget> BackReferences,
    bool IsTenantScoped = false,
    MemberMap? Tenant = null,
    EquatableArray<string> ColumnNames = default,
    EquatableArray<string> KeyedChildren = default,
    string? Persistence = null,
    EquatableArray<MappedColumn> LentColumns = default,
    EquatableArray<string> UnlentColumns = default,
    string? IdDisplay = null,
    string? HierarchyRootIdentity = null,
    string? HierarchyRootDisplay = null,
    EquatableArray<string> Lineage = default
);

/// <summary>
/// A <c>ManyToOne</c> of an entity as the collection of another entity sees it (ADR-0009): the field
/// the collection's <c>Inverse</c> names, the entity it points to, the foreign key columns in the
/// key's leaf order (ADR-0026) and the reference type of the field and its states, which the owner's
/// persistence reads the key through.
/// </summary>
internal sealed record BackReferenceTarget(
    string FieldName,
    string TargetIdentity,
    EquatableArray<string> ColumnNames,
    bool IsKeyOnly,
    string TargetType,
    string IdType,
    string KeyFieldType,
    ReferenceFacts? Facts,
    string TargetDisplay,
    string IdDisplay,
    string DeclaringType
)
{
    /// <summary>The reference of <paramref name="member"/> as a collection sees it.</summary>
    public static BackReferenceTarget Of(MemberMap member) =>
        new(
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
            member.Reference.IdDisplay,
            member.DeclaringType
        );
}

/// <summary>
/// A one-to-many collection of a mapping, as the reader found it (ADR-0009): the field, the child
/// and the child's field named by <c>Inverse</c>, and the cascade as the integer of the flags.
/// <see cref="Index"/> is the position among the mapping's collections in declaration order, the one
/// place that order lives (edge, loader and cascade call all follow it). The resolver completes
/// <see cref="InverseColumns"/> and <see cref="BackReference"/> from the child's mapping.
/// </summary>
internal sealed record CollectionMap(
    int Index,
    string Name,
    string FieldName,
    string ChildType,
    string ChildIdentity,
    string ChildDisplay,
    string? InverseField,
    int Cascade,
    SourceSpan? Call,
    int BatchSize = 1,
    EquatableArray<string> InverseColumns = default,
    ReferenceStates? BackReference = null,
    string? BackReferenceKeyType = null,
    bool ChildIsPublic = true,
    EquatableArray<string> KeyColumns = default,
    bool OptimisticLock = true,
    string? InverseDeclaringType = null,
    EquatableArray<string> ChildLineage = default
)
{
    /// <summary>Whether the collection owns the key columns (<c>.Key</c>, ADR-0019) instead of the child's <c>ManyToOne</c> (<c>.Inverse</c>).</summary>
    public bool IsKeyOwning => KeyColumns.Count > 0;

    /// <summary>
    /// Whether the collection owns its children: its cascade saves them with their owner, deletes
    /// them with it and deletes the ones removed from it (<c>Cascade.All | Cascade.DeleteOrphans</c>).
    /// A key-owning collection always does (TORP0062).
    /// </summary>
    public bool OwnsItsChildren => (Cascade & CascadeFlags.Owning) == CascadeFlags.Owning;

    /// <summary>The child's columns that hold the owner's key, in key order: the ones declared by <c>.Key</c>, or the inverse reference's.</summary>
    public EquatableArray<string> ForeignKeyColumns => IsKeyOwning ? KeyColumns : InverseColumns;

    /// <summary>The accessors of a collection: its field, the child's key field and the reader of that key.</summary>
    public IEnumerable<string> AccessorNames =>
        IsKeyOwning
            ? [Name]
            :
            [
                Name,
                Name + GeneratedCodeNames.CollectionInverse,
                Name + GeneratedCodeNames.CollectionBackReference,
                Name + GeneratedCodeNames.CollectionOwnerWrite,
            ];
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

/// <summary>
/// The typed getter of <c>DbDataReader</c> that reads a provider type without boxing. These are the
/// abstract getters, so every provider implements them; any other type has <see cref="None"/> and is
/// read with <c>GetFieldValue&lt;T&gt;</c>.
/// </summary>
internal enum TypedGetter
{
    None,
    Boolean,
    Byte,
    Int16,
    Int32,
    Int64,
    Float,
    Double,
    Decimal,
    Char,
    String,
    Guid,
    DateTime,
}

/// <summary>
/// One database column and the field it is read into. <see cref="Getter"/> reads the type the
/// provider returns: the converter's provider type when there is a conversion, else
/// <see cref="ReadType"/>. <see cref="EnumMembers"/> holds the constants of the enum the field is,
/// which a query written as text may name; null for any other type.
/// </summary>
internal sealed record MappedColumn(
    ColumnSource Source,
    string Name,
    string FieldName,
    string FieldType,
    string FieldTypeDisplay,
    string ReadType,
    NullHandling NullHandling,
    string ColumnName,
    ColumnConversion? Conversion,
    TypedGetter Getter,
    bool ValueIsPublic,
    bool ProviderIsText,
    EquatableArray<EnumConstant>? EnumMembers,
    bool ProviderIsReference = false,
    bool SupportsColumnSlice = true
)
{
    /// <summary>The type exchanged with the provider: read from the reader and bound as a parameter.</summary>
    public string ProviderType => Conversion?.Provider ?? ReadType;

    /// <summary>
    /// What two columns that hold one key value must agree on: the provider type, with the database
    /// type the conversion names, as a native enum does. PostgreSQL accepts no foreign key between a
    /// native enum and the text of its labels.
    /// </summary>
    public string StoredType =>
        Conversion?.DatabaseTypeExpression is { } database
            ? $"{ProviderType.TrimEnd('?')} ({database})"
            : ProviderType.TrimEnd('?');

    /// <summary>
    /// What schema validation compares (ADR-0029): a <c>ColumnDefinition</c> with the provider
    /// type (its nullable annotations dropped, which <c>typeof</c> refuses), whether the field holds
    /// null and the database type the binder names.
    /// </summary>
    public string DefinitionExpression(bool forceNonNull = false)
    {
        var nullable = !forceNonNull && NullHandling == NullHandling.ReadAsNull ? "true" : "false";
        var databaseType = Conversion?.DatabaseTypeExpression is { } named ? $", {named}" : "";

        return $"new {Emission.TorporRuntime.ColumnDefinition}({GeneratedSyntax.Literal(ColumnName)}, typeof({ProviderType.Replace("?", "")}), {nullable}{databaseType})";
    }

    public string CriteriaValueType => Conversion?.Domain ?? ReadType;

    /// <summary>The expression that turns the provider value read into the field's value.</summary>
    public string ReadValue(
        string provided,
        string table,
        string fromProvider = GeneratedCodeNames.FromProvider
    ) => Conversion?.ReadCall(provided, ColumnName, table, fromProvider) ?? provided;

    /// <summary>The expression that turns the field's value into the provider value.</summary>
    public string ToProviderValue(string value) => Conversion?.ToProviderCall(value) ?? value;

    /// <summary>The statement that binds an already converted value.</summary>
    public string BindValue(string providerValue) =>
        Conversion?.BindCall(providerValue) ?? $"sink.Add<{ProviderType}>({providerValue})";

    /// <summary>The statement that binds NULL, typed with the provider type.</summary>
    public string BindNull() => Conversion?.BindNullCall() ?? $"sink.AddNull<{ProviderType}>()";

    /// <summary>The type of the column's property in the snapshot struct.</summary>
    public string SnapshotType(string fieldType) => Conversion?.SnapshotType ?? fieldType;

    /// <summary>The expression of what the snapshot keeps of the column's value.</summary>
    public string SnapshotValue(string value) =>
        Conversion?.SnapshotCall(value, NullHandling) ?? value;

    /// <summary>
    /// The expression that tests whether <paramref name="value"/> differs from
    /// <paramref name="snapshot"/>, or null to use the default equality comparer on
    /// <see cref="SnapshotValue"/>.
    /// </summary>
    public string? SnapshotChanged(string value, string snapshot) =>
        Conversion?.SnapshotChangedCall(value, snapshot, NullHandling);

    /// <summary>Whether a criteria descriptor can name the column.</summary>
    public bool AllowsCriteria => Conversion?.AllowsCriteria ?? true;

    /// <summary>How the field is named in <c>Verify()</c> messages.</summary>
    public string Description =>
        Source == ColumnSource.Property
            ? $"auto-property {Name} ({FieldTypeDisplay})"
            : $"field {FieldName} ({FieldTypeDisplay})";
}

/// <summary>A mapped column at its shared physical shape ordinal.</summary>
internal sealed record PhysicalColumn(MemberMap Member, MappedColumn Column, int Ordinal);

/// <summary>
/// How a column's value is converted: what does it (a converter type, or the metadata expression of
/// a JSON document), the domain and provider types it declares (the domain type may differ from the
/// field type in nullability only: an oblivious field is read as nullable), and the code that reads,
/// converts, binds and snapshots through it. The variants (a named converter, an enum storage, a
/// JSON document) emit differently, so the emitters ask the conversion instead of testing which it is.
/// </summary>
internal abstract record ColumnConversion(string Converter, string Domain, string Provider)
{
    /// <summary>How <c>AddTo</c> registers the domain type (ADR-0006, Decision 5).</summary>
    public abstract DomainRegistration Registration { get; }

    /// <summary>
    /// The expression that turns the provider value read into the domain value. A converter is
    /// called through <paramref name="fromProvider"/>, the generic read helper of the writing class.
    /// </summary>
    public abstract string ReadCall(
        string provided,
        string columnName,
        string table,
        string fromProvider
    );

    /// <summary>The expression that turns a domain value into the provider value.</summary>
    public abstract string ToProviderCall(string value);

    /// <summary>The statement that binds an already converted value.</summary>
    public virtual string BindCall(string providerValue) =>
        $"sink.Add<{Provider}>({providerValue})";

    /// <summary>The statement that binds NULL.</summary>
    public virtual string BindNullCall() => $"sink.AddNull<{Provider}>()";

    /// <summary>
    /// The type the snapshot keeps instead of the field's value, or null when it keeps the field's
    /// own value, which dirty checking then compares with its type's equality. It,
    /// <see cref="SnapshotCall"/>, and <see cref="SnapshotChangedCall"/> are one strategy.
    /// </summary>
    public virtual string? SnapshotType => null;

    /// <summary>
    /// Whether a NULL column is refused before the read even for a non-nullable value-type field,
    /// whose typed getter refuses NULL by itself, because the provider value is a reference (text)
    /// that the getter would refuse with a cast error naming neither the column nor the field.
    /// </summary>
    public virtual bool RefusesNullBeforeRead => false;

    /// <summary>The expression of what the snapshot keeps of a field's value; the value itself unless <see cref="SnapshotType"/> says otherwise.</summary>
    public virtual string SnapshotCall(string value, NullHandling nulls) => value;

    /// <summary>
    /// The expression that tests whether a field's current <paramref name="value"/> differs from
    /// its captured <paramref name="snapshot"/>, or null to compare <see cref="SnapshotCall"/>
    /// with the default equality comparer.
    /// </summary>
    public virtual string? SnapshotChangedCall(string value, string snapshot, NullHandling nulls) =>
        null;

    /// <summary>Whether a criteria descriptor can name the column.</summary>
    public virtual bool AllowsCriteria => true;

    /// <summary>
    /// The criteria descriptor kind this conversion requires, or <see langword="null"/> to use the
    /// default scalar/text column selection.
    /// </summary>
    public virtual CriteriaDescriptor? CriteriaDescriptor => null;

    /// <summary>
    /// Why a column with this conversion cannot be compared directly by a flat signature query
    /// (<c>TORP0082</c>), or <see langword="null"/> when it is comparable.
    /// </summary>
    public virtual string? NonComparabilityReason(string criteriaType, string columnName) => null;

    /// <summary>
    /// The expression of the database type the binder names for the column (<c>jsonb</c>, a native
    /// enum's type), which schema validation compares (ADR-0029); null when it names none.
    /// </summary>
    public virtual string? DatabaseTypeExpression => null;

    /// <summary>
    /// The statements of <c>AddTo</c> this conversion writes for itself for one column of
    /// <paramref name="table"/>; none for a converter, which <see cref="Registration"/> registers.
    /// </summary>
    public virtual IEnumerable<string> RegistrationStatements(MappedTable table, string column) =>
        [];
}

/// <summary>
/// A converter the mapping names (<c>ConvertedBy</c>), called through the generic helpers of the
/// persistence. <see cref="Registration"/> says how <c>AddTo</c> registers its domain type.
/// </summary>
internal sealed record ConverterConversion(
    string Converter,
    string Domain,
    string Provider,
    DomainRegistration Registration
) : ColumnConversion(Converter, Domain, Provider)
{
    public override DomainRegistration Registration { get; } = Registration;

    public override string ReadCall(
        string provided,
        string columnName,
        string table,
        string fromProvider
    ) => $"{fromProvider}<{Converter}, {Domain}, {Provider}>({provided})";

    public override string ToProviderCall(string value) =>
        $"{GeneratedCodeNames.ToProvider}<{Converter}, {Domain}, {Provider}>({value})";
}

/// <summary>
/// An enum stored by the generator (ADR-0021): the converter it generated, called directly. It
/// registers through its own statements, not as a converter of its domain type.
/// </summary>
internal sealed record EnumConversion(EnumStorage Storage)
    : ColumnConversion(Storage.ConverterType, Storage.EnumType, Storage.ProviderType)
{
    public override DomainRegistration Registration => DomainRegistration.None;

    /// <summary>The converter names the column and the table when the stored value is not a declared one.</summary>
    public override string ReadCall(
        string provided,
        string columnName,
        string table,
        string fromProvider
    ) =>
        $"{Converter}.FromProviderOrThrow({provided}, {GeneratedSyntax.Literal(columnName)}, {GeneratedSyntax.Literal(table)})";

    public override string ToProviderCall(string value) => $"{Converter}.ToProvider({value})";

    public override string BindCall(string providerValue) => Storage.BindCall(providerValue);

    public override string BindNullCall() => Storage.BindNullCall();

    public override string? DatabaseTypeExpression => Storage.DatabaseTypeExpression;

    /// <summary>The storage, by its key, and the column, for the DDL that constrains it.</summary>
    public override IEnumerable<string> RegistrationStatements(MappedTable table, string column) =>
        [Storage.ConversionStatement(), Storage.ColumnStatement(table, column)];
}

/// <summary>How <c>AddTo</c> registers a converter's domain type (ADR-0006, Decision 5).</summary>
internal enum DomainRegistration
{
    /// <summary>
    /// Not registered: a provider type, whose converter applies to its mapped column only, or a
    /// <c>Nullable&lt;X&gt;</c>, which the catalog cannot register.
    /// </summary>
    None,

    /// <summary>A value type: <c>MappingCatalog.AddStructConversion</c>, which covers <c>T?</c> too.</summary>
    Struct,

    /// <summary>A reference type: <c>MappingCatalog.AddClassConversion</c>.</summary>
    Class,
}

/// <summary>
/// One value conversion <c>AddTo</c> registers: the converter's domain type, its provider type and
/// the converter, as generated code names them.
/// </summary>
internal sealed record ValueConversionEntry(
    DomainRegistration Registration,
    string Domain,
    string Provider,
    string Converter
);

/// <summary>
/// One registration of the per-assembly registry: the mapping's name (for messages), its CLR metadata
/// name (to find its class), the CLR identity of the entity (to find entities mapped twice), the
/// type arguments of <c>MappingCatalog.Add&lt;TPersistence, TEntity, TId, TSnapshot&gt;()</c>, as
/// generated code names them, and the value conversions and component types of the mapping. Only
/// type names, so edits inside a mapping that change none of them do not invalidate it.
/// </summary>
internal sealed record RegistryEntry(
    string Mapping,
    string MappingMetadataName,
    string Persistence,
    string Entity,
    string EntityIdentity,
    string Id,
    string Snapshot,
    EquatableArray<ValueConversionEntry> ValueConversions,
    EquatableArray<string> ComponentTypes,
    EquatableArray<string> RegistrationStatements,
    bool HasPersistence = true,
    EquatableArray<SubclassRegistration> Subclasses = default
);

/// <summary>
/// Result of reading one mapping: the map when it is valid, and its diagnostics. The identity of the
/// entity is kept even when the mapping is rejected, so the mappings that reference it know it is
/// mapped and do not report it as missing.
/// </summary>
internal sealed record MappingResult(
    EntityMap? Map,
    EquatableArray<PipelineDiagnostic> Diagnostics,
    string EntityIdentity,
    SubclassMap? Subclass = null,
    bool IsSubclass = false,
    bool IsAbstract = false,
    string? MappingName = null,
    string? MappingMetadataName = null,
    string? EntityDisplayName = null,
    SourceSpan? DeclarationSpan = null,
    EquatableArray<string> AncestorIdentities = default,
    EquatableArray<string> OrphanAncestors = default,
    string? HierarchyRootIdentity = null
);

/// <summary>
/// Every mapped entity of the compilation, as the mappings that reference one see it: the valid ones
/// (<see cref="Targets"/>) and the identities of those rejected for a diagnostic of their own
/// (<see cref="Rejected"/>), which the build already fails on.
/// </summary>
internal sealed record MappedEntities(
    EquatableArray<ReferenceTarget> Targets,
    EquatableArray<string> Rejected
);
