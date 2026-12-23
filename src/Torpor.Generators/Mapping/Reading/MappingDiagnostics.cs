using Microsoft.CodeAnalysis;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping.Reading;

internal static partial class MappingDiagnostics
{
    private const string Category = "Torpor.Mapping";

    public static readonly DiagnosticDescriptor UnsupportedStatement = new(
        "TORP0001",
        "Unsupported mapping statement",
        "Mappings are read at build time and may only call the mapping DSL: {0}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor NonConstantName = new(
        "TORP0002",
        "Mapping name must be a constant",
        "'{0}' must be a string literal or constant",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor UnsupportedSelector = new(
        "TORP0003",
        "Unsupported property selector",
        "A property selector must be a direct member access such as 'x => x.Name'",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor IncompleteMapping = new(
        "TORP0004",
        "Incomplete mapping",
        "The mapping of {0} must call {1} exactly once",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor UnsupportedConstructor = new(
        "TORP0005",
        "Unsupported mapping constructor",
        "A mapping must declare exactly one parameterless instance constructor",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor DuplicateColumn = new(
        "TORP0006",
        "Duplicate column",
        "Column '{0}' is mapped more than once",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor NotABaseClass = new(
        "TORP0007",
        "DeclaredOn type is not a base class",
        "'{0}' is not a base class of '{1}'",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor DuplicateMember = new(
        "TORP0008",
        "Duplicate member name",
        "Members {0} map to the same generated name (names are compared ignoring letter case)",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InvalidComponent = new(
        "TORP0009",
        "Invalid component",
        "Component '{0}' must be a struct that implements IEquatable<{0}> and maps at least one column",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor UnsupportedMappingClass = new(
        "TORP0010",
        "Unsupported mapping class",
        "A mapping must be a non-generic, non-nested and non-partial class",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InvalidMappingName = new(
        "TORP0011",
        "Invalid mapping name",
        "Mapping '{0}' must be named after its entity with the 'Mapping' suffix, such as 'OrderMapping'",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor GeneratedTypeConflict = new(
        "TORP0012",
        "Generated type conflicts with an existing type",
        "Namespace '{0}' already declares '{1}', which mapping '{2}' generates",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor RepeatedSetting = new(
        "TORP0013",
        "Repeated mapping setting",
        "'{0}' is set more than once on the same member; only one is allowed",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InvalidMemberName = new(
        "TORP0014",
        "Invalid member name",
        "Member name '{0}', derived from '{1}', is not a valid C# identifier or is reserved by the generated code",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor ComponentFieldMismatch = new(
        "TORP0015",
        "Component field mismatch",
        "Component '{0}' has no instance field {1} of type '{2}'{3}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor UnmappedComponentField = new(
        "TORP0016",
        "Unmapped component field",
        "Component '{0}' does not map {1}, which hydration would leave at its default value",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InaccessibleType = new(
        "TORP0017",
        "Type is not accessible to the generated code",
        "Type '{0}' is not accessible to the generated persistence code; declare it internal or public, outside private, protected and file types",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InheritedProperty = new(
        "TORP0018",
        "Inherited property",
        "Property '{0}' is declared on base class '{1}'; map its backing field instead: Field<{2}>(\"<{0}>k__BackingField\").DeclaredOn<{1}>()",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor EmptyName = new(
        "TORP0019",
        "Mapping name is empty or whitespace",
        "Name passed to '{0}' must not be empty or whitespace",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    /// <summary>
    /// The only non-blocking rule: users may lower its severity or suppress it, and the mapping then
    /// still generates, reading NULL into the oblivious reference type as null.
    /// </summary>
    public static readonly DiagnosticDescriptor ObliviousNullability = new(
        "TORP0020",
        "Nullability is unknown",
        "Nullability of {0} is unknown because nullable annotations are disabled; enable nullable reference types (#nullable enable) where it is declared",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: [PipelineDiagnostic.NonBlockingTag]
    );

    public static readonly DiagnosticDescriptor NullableConverterField = new(
        "TORP0021",
        "Nullable field needs the lifted converter",
        "'{0}' is nullable; use the lifted ConvertedBy<TConverter, {1}, TProvider>() so the converter never receives NULL",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InvalidIdentifierType = new(
        "TORP0022",
        "Unsupported identifier type",
        "Identifier type '{0}' must be non-nullable and implement IEquatable<{0}>, because sessions key their identity map on it",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor DuplicateEntityMapping = new(
        "TORP0023",
        "Entity mapped more than once",
        "Entity '{0}' is mapped more than once in this assembly ({1}); a catalog holds one mapping per entity",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor BoxingComparison = new(
        "TORP0024",
        "Field type would be boxed by dirty checking",
        "Field type '{0}' is a struct that does not implement IEquatable<{0}>; dirty checking would box it",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor ColumnsDifferOnlyInCase = new(
        "TORP0026",
        "Columns differ only in letter case",
        "Columns {0} differ only in letter case; query results are matched ignoring case, so Torpor could not tell them apart. Give them names that differ in more than case.",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor NullableProviderType = new(
        "TORP0025",
        "Converter provider type is nullable",
        "Converter '{0}' declares the provider type '{1}', a Nullable<T>; converters never receive or return NULL, so declare '{2}' and let the field's nullability decide NULL",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor ReferenceTargetNotMapped = new(
        "TORP0028",
        "The ManyToOne target is not mapped in this compilation",
        "The target '{1}' of the reference '{0}' has no mapping in this compilation; map it here (a mapping in another assembly cannot be read yet)",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor ReferenceIdentifierMismatch = new(
        "TORP0029",
        "The ManyToOne identifier type is not the target's",
        "The reference '{0}' declares the identifier type '{2}', but '{1}' is identified by '{3}'",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    // TORP0030 (no usable generated LazyRef) and TORP0032 (LazyRef is readonly or an auto-property) are
    // retired with LazyRef and Torpor.Domain (ADR-0022); retired ids are never reused.
    public static readonly DiagnosticDescriptor ReferenceTypeNotDeclared = new(
        "TORP0068",
        "The assembly names no reference type",
        "The reference '{0}' needs the domain's reference type, which this assembly names once with [assembly: ReferenceType(typeof(Reference<,>))] (ADR-0022); or map the member as the key alone with .KeyOnly()",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor ReferenceTypeShape = new(
        "TORP0069",
        "The reference type does not have the shape Torpor reads",
        "The reference type '{0}' does not have the shape Torpor reads: {1}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor ReferenceTypeConstraint = new(
        "TORP0070",
        "The reference type cannot be closed over the target and its key",
        "The reference type '{0}' cannot be closed over the target '{1}' and the key '{2}' of the reference '{3}': {4}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor ReferenceTypeNullability = new(
        "TORP0071",
        "The union's constructors take states that are not nullable",
        "The reference type '{0}' is a union whose constructors take non-nullable state types: a switch over it without a null arm compiles silently and throws on default. Take Loaded<T>? and Unloaded<TId>? instead.",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        customTags: [PipelineDiagnostic.NonBlockingTag]
    );

    public static readonly DiagnosticDescriptor ReferenceCycle = new(
        "TORP0031",
        "Self-reference or cycle of ManyToOne references",
        "The {0} of '{1}' to '{2}' closes a cycle of many-to-one references and key-owning collections (a self-reference is one); a flush rank cannot order it. Map the key of a reference as a plain field instead.",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor CollectionChildNotMapped = new(
        "TORP0033",
        "The OneToMany child is not mapped in this compilation",
        "The child '{1}' of the collection '{0}' has no mapping in this compilation; map it here (a mapping in another assembly cannot be read yet)",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor CollectionWithoutInverse = new(
        "TORP0034",
        "OneToMany has no Inverse",
        "The collection '{0}' must declare who owns the key: .Key(\"column\") (the collection owns the key) or .Inverse(\"childField\") (the child's reference owns it)",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor CollectionInverseNotAReference = new(
        "TORP0035",
        "The OneToMany Inverse is not a ManyToOne of the child back to this entity",
        "The collection '{0}' names '{1}' as its inverse, but '{2}' has no ManyToOne field '{1}' that points to '{3}'",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor CollectionCascadeNotConstant = new(
        "TORP0036",
        "The OneToMany Cascade is not a constant of Cascade",
        "The cascade of the collection '{0}' must be a compile-time constant of Cascade with defined flags (None, Persist, Remove, DeleteOrphans, All)",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor CollectionsShareInverse = new(
        "TORP0037",
        "Two collections name the same child back-reference",
        "The collections {0} name the same back-reference '{1}' of '{2}'; they would load the same rows",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor CollectionKeyAndInverse = new(
        "TORP0061",
        "OneToMany has both Key and Inverse",
        "The collection '{0}' declares both .Key(...) and .Inverse(...); the collection owns the key or the child's reference does, not both",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor CollectionKeyCascade = new(
        "TORP0062",
        "A key-owning OneToMany must cascade All and DeleteOrphans",
        "The collection '{0}' owns its key, so removing a child deletes it and a child cannot outlive its owner: declare .Cascade(Cascade.All | Cascade.DeleteOrphans), exactly",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor CollectionKeyChildShared = new(
        "TORP0063",
        "A child has more than one owner of its key",
        "The child '{1}' of the key-owning collection '{0}' is also {2}; two members would say who the parent is; use .Inverse for the bidirectional model, or give each child type one key-owning collection",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InvalidVersion = new(
        "TORP0038",
        "Invalid counter version",
        "The version '{0}' is a '{1}'; a counter version is an int or a long, nullable or not, or a struct converted to one of them (ConvertedBy), because the session increments it; for PostgreSQL's xmin, use Version<uint>(…).Column(\"xmin\").Generated(VersionGeneration.Always)",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InvalidGeneratedVersion = new(
        "TORP0056",
        "Invalid generated version",
        "The generated version '{0}' must be a uint, a uint? or a struct converted to uint (ConvertedBy), mapped to the column \"xmin\" (PostgreSQL's row version); it is '{1}' on column '{2}'",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InvalidVersionConverterProvider = new(
        "TORP0122",
        "Invalid version converter provider type",
        "The version '{0}' is stored as '{1}' by its converter; a counter version's converter stores int or long, and a generated version's (Generated(VersionGeneration.Always)) stores uint",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor ConvertedVersionNotStruct = new(
        "TORP0123",
        "Converted version is not a struct",
        "The version '{0}' is a '{1}'; a converted version is a struct, nullable or not, such as a readonly record struct over the stored value",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor SystemColumnMapped = new(
        "TORP0057",
        "A system column is mapped as a writable column",
        "The column '{0}' of '{1}' is a PostgreSQL system column, which cannot be inserted or updated; map xmin with Version<uint>(…).Column(\"xmin\").Generated(VersionGeneration.Always)",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor GenerationNotConstant = new(
        "TORP0058",
        "The version Generated argument is not a constant of VersionGeneration",
        "The generation of the version '{0}' must be a compile-time constant of VersionGeneration with a defined value (Never, Always)",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor MultipleVersions = new(
        "TORP0039",
        "More than one Version",
        "An entity has at most one Version; '{0}' is the second",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor CriteriaMemberConflict = new(
        "TORP0040",
        "Generated column member conflicts",
        "Generated column member '{0}' for '{1}' conflicts with {2}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InvalidTenant = new(
        "TORP0041",
        "Invalid TenantId type or converter",
        "TenantId '{0}' must be non-nullable Guid, or a non-nullable equatable value object explicitly converted to non-nullable Guid",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor MultipleTenants = new(
        "TORP0042",
        "More than one TenantId",
        "An entity has at most one TenantId; '{0}' is the second",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor GlobalToTenantAssociation = new(
        "TORP0043",
        "Global-to-tenant association",
        "Global entity '{0}' cannot associate with tenant-scoped entity '{1}'",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor BatchSizeNotConstant = new(
        "TORP0059",
        "The OneToMany BatchSize is not a constant of at least 1",
        "The batch size of the collection '{0}' must be a compile-time constant int of at least 1",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor CollectionOptimisticLockNotConstant = new(
        "TORP0101",
        "The OneToMany OptimisticLock is not a constant",
        "The OptimisticLock of the collection '{0}' must be a compile-time constant bool",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InvalidComponentIdentifier = new(
        "TORP0110",
        "Invalid component identifier",
        "Component identifier '{0}' must be a readonly non-nullable struct implementing IEquatable<T> for itself",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor NullableIdentifierLeaf = new(
        "TORP0111",
        "Nullable component identifier leaf",
        "Component identifier leaf '{0}' must not be nullable",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor KeyColumnCountMismatch = new(
        "TORP0112",
        "Key column count differs from the key's leaves",
        "'{0}' names {1} column(s) for a key of '{2}' that has {3} leaf(s); name one column per leaf",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InvalidColumnList = new(
        "TORP0113",
        "Invalid composite column list",
        "The columns of '{0}' must be one or more distinct non-empty compile-time string constants, written as arguments",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor SharedColumnTypeMismatch = new(
        "TORP0114",
        "Shared key column has another type than the key's leaf",
        "The column '{0}' of '{1}' is shared with another member of the entity, but that member reads '{2}' and the key's leaf is '{3}'",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor EveryKeyColumnShared = new(
        "TORP0115",
        "Every key column is shared",
        "Every column of '{0}' is mapped by another member, so it would write nothing; leave at least one column its own",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor ColumnAndColumns = new(
        "TORP0116",
        "Column and Columns together",
        "The reference '{0}' names its foreign key with both Column and Columns; use Column for a key of one column, Columns for a composite key",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor SharedColumnNotAKeyLeaf = new(
        "TORP0117",
        "A shared column must be a key leaf",
        "The column '{0}' of '{1}' is a column of {2}, which is not a leaf of the key; a composite reference or collection key shares a column only with a key leaf, because an update could change any other column alone",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor UnsupportedJsonbStorage = new(
        "TORP0120",
        "The member cannot be stored as jsonb",
        "{0} cannot be stored as jsonb: {1}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor UnreadableJsonbMetadata = new(
        "TORP0121",
        "The jsonb metadata cannot be read",
        "The metadata of {0} must be the JsonTypeInfo<{1}> of Context.Default.Member of a JsonSerializerContext, or an accessible static JsonTypeInfo<{1}> member: {2}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor MultipleSchemas = new(
        "TORP0044",
        "More than one Schema",
        "A mapping calls Schema at most once; a table belongs to one schema",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor FlagsAsText = new(
        "TORP0064",
        "A [Flags] enum cannot be stored as text or as a native enum",
        "'{0}' is a [Flags] enum, so '{1}' cannot store it: a combination of flags is one integer. Store it as an integer (the default).",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor SameValueMembers = new(
        "TORP0065",
        "Two enum members have the same value",
        "'{0}' has members that share one value ({1}), so '{2}' cannot choose a name for it. Store it as an integer, or give the members distinct values.",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor ConflictingEnumStorage = new(
        "TORP0066",
        "The enum storage is declared twice",
        "{0} declares how its value is stored more than once: use one of AsInteger, AsString, AsNativeEnum or ConvertedBy",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor UnsignedLongEnum = new(
        "TORP0067",
        "A ulong enum has no integer storage",
        "'{0}' is backed by ulong, which no PostgreSQL integer holds. Store it as text with AsString, or give it a smaller underlying type.",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InvalidNativeTypeName = new(
        "TORP0102",
        "Invalid native enum type name",
        "'{0}' is not a native enum type name: use an unquoted identifier or schema.identifier, with no white space or quotes and at most 63 bytes in each part",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor UnusableEnumName = new(
        "TORP0103",
        "An enum member name cannot be used",
        "'{0}' stores {1}; every member needs one non-empty name, unique among the members",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor UnreadableEnumNames = new(
        "TORP0104",
        "The custom enum names cannot be read",
        "The custom names are not usable: {0}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor LongNativeLabel = new(
        "TORP0105",
        "A native enum label is too long",
        "'{0}' would store the label '{1}' in a native enum, and PostgreSQL limits a label to 63 bytes",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor EmptyEnum = new(
        "TORP0106",
        "An enum with no members cannot be stored",
        "'{0}' declares no member, so no value could be stored or accepted. Give it a member, or map a different type.",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor UnknownNamingPolicy = new(
        "TORP0107",
        "The naming policy is not a value of EnumNaming",
        "{0} is not a value of EnumNaming; use one of its members",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor UnreadableMutable = new(
        "TORP0135",
        "The Mutable call cannot be read",
        "The Mutable call of '{0}' cannot be read: {1}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor ImmutableOrphanDeletion = new(
        "TORP0136",
        "An immutable entity's collection never deletes orphans",
        "'{0}' is immutable, so its collection '{1}' never deletes orphans",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        customTags: [PipelineDiagnostic.NonBlockingTag]
    );

    public static readonly DiagnosticDescriptor SubclassRootNotMapped = new(
        "TORP0150",
        "Subclass mapping has no mapped root",
        "'{0}' has no ClassMapping ancestor in this assembly; map its base class",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor SubclassRootHasNoDiscriminator = new(
        "TORP0151",
        "Hierarchy root has no discriminator",
        "The subclass mapping of '{0}' inherits from '{1}', whose ClassMapping declares no Discriminator",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InvalidDiscriminatorType = new(
        "TORP0152",
        "Unsupported discriminator type",
        "Discriminator '{0}' uses unsupported type '{1}'; use string, int, char, or an enum",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor CrossAssemblySubclass = new(
        "TORP0153",
        "Subclass mapping lives in another assembly",
        "The subclass mapping of '{0}' must live in the same assembly as its root mapping '{1}'",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor MissingDiscriminatorValue = new(
        "TORP0154",
        "Concrete hierarchy type omits DiscriminatorValue",
        "Concrete entity '{0}' in a TPH hierarchy must call DiscriminatorValue(value)",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor AbstractDiscriminatorValue = new(
        "TORP0155",
        "Abstract hierarchy type calls DiscriminatorValue",
        "Abstract entity '{0}' must not call DiscriminatorValue; only concrete types have rows",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor DuplicateHierarchyMapping = new(
        "TORP0156",
        "Entity has conflicting hierarchy mappings",
        "Entity '{0}' cannot have multiple mappings across ClassMapping and SubclassMapping ({1})",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor RootOnlySettingOnSubclass = new(
        "TORP0157",
        "Subclass mapping calls a root-only setting",
        "SubclassMapping<{0}> cannot call '{1}'; declare it on the root ClassMapping",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor DuplicateHierarchyColumn = new(
        "TORP0158",
        "Duplicate column in TPH hierarchy",
        "Column '{0}' is duplicated in hierarchy '{1}' ({2}), ignoring letter case",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor MultipleKeyOwningEdgesInHierarchy = new(
        "TORP0159",
        "Hierarchy has more than one key-owning collection",
        "Collection '{0}' targets '{1}'; hierarchy '{2}' already has a key-owning OneToMany",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InvalidDiscriminatorValue = new(
        "TORP0160",
        "Invalid discriminator value",
        "The DiscriminatorValue of '{0}' must be a non-null compile-time constant assignable to '{1}'",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor DuplicateDiscriminatorValue = new(
        "TORP0161",
        "Duplicate discriminator value",
        "Discriminator value '{0}' is already used in the TPH hierarchy rooted at '{1}' ({2})",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor HierarchyHasNoConcreteType = new(
        "TORP0162",
        "TPH hierarchy has no concrete mapped type",
        "Hierarchy rooted at '{0}' has no concrete mapped type; map a concrete subclass",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor TooManyConcreteSubtypes = new(
        "TORP0163",
        "TPH hierarchy exceeds 255 concrete types",
        "The TPH hierarchy rooted at '{0}' has {1} concrete mapped types, exceeding the maximum of 255",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor RepeatedDiscriminatorSetting = new(
        "TORP0164",
        "Repeated discriminator setting",
        "'{0}' can be called at most once on '{1}'",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InvalidDiscriminatorEnumStorage = new(
        "TORP0165",
        "Invalid discriminator enum storage",
        "The discriminator '{0}' has invalid enum storage: {1}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    /// <summary>
    /// Temporary: removed when ADR-0034 Slice 7 supports session contexts over a hierarchy and
    /// ADR-0035 many-to-many with one.
    /// </summary>
    public static readonly DiagnosticDescriptor HierarchyFeatureNotSupported = new(
        "TORP0166",
        "Session context or many-to-many over a hierarchy not supported yet",
        "{0} is not supported yet by table-per-hierarchy inheritance",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor HierarchyColumnsNeverStored = new(
        "TORP0167",
        "Hierarchy columns that no concrete type stores",
        "'{0}' maps columns that no concrete type stores, which a hierarchy allows only when a concrete type has columns of its own",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor AbstractSubclassNeverRegistered = new(
        "TORP0168",
        "Abstract subclass with no concrete type below it",
        "'{0}' is abstract and no concrete type below it is mapped, so it is not registered and cannot be queried",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor UnstorableDiscriminatorValue = new(
        "TORP0169",
        "Discriminator value the column cannot store",
        "The DiscriminatorValue of '{0}' cannot be stored: {1}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InvalidElementBagField = new(
        "TORP0190",
        "Invalid element collection field",
        "The element collection field '{0}' must be a valid accessible IList<{1}> field name",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InvalidElementBagTable = new(
        "TORP0191",
        "Invalid element collection table",
        "The element collection '{0}' has an invalid table or schema: {1}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor ElementBagTableCollision = new(
        "TORP0192",
        "Element collection table collides with another table",
        "The table '{0}' of element collection '{1}' collides with {2}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor NullableElementBagType = new(
        "TORP0193",
        "Element collection type is nullable",
        "The element collection '{0}' cannot hold nullable type '{1}'; bag elements must be non-nullable",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InvalidElementBagType = new(
        "TORP0194",
        "Unsupported element collection type",
        "The element collection '{0}' cannot hold type '{1}': {2}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InvalidElementComponent = new(
        "TORP0195",
        "Invalid element collection component",
        "The component element collection '{0}' is invalid: {1}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor DisallowedElementBagModifier = new(
        "TORP0196",
        "Disallowed modifier or leaf on element collection",
        "The element collection '{0}' cannot use '{1}': {2}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor ElementBagShapeConflict = new(
        "TORP0197",
        "Element collection must declare Element or Component",
        "The element collection '{0}' must call exactly one of .Element(...) or .Component(...)",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InvalidElementBagColumn = new(
        "TORP0198",
        "Invalid element collection column",
        "The scalar element collection '{0}' has an invalid element column: {1}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InvalidElementBagTenantColumn = new(
        "TORP0199",
        "Invalid element collection tenant column",
        "The tenant column of element collection '{0}' is invalid: {1}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor IneffectiveElementOptimisticLock = new(
        "TORP0200",
        "OptimisticLock has no effect on this owner",
        "'{0}' is {1}, so explicit OptimisticLock(true) on element collection '{2}' never fires",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        customTags: [PipelineDiagnostic.NonBlockingTag]
    );

    public static readonly DiagnosticDescriptor ElementBagWithoutKey = new(
        "TORP0201",
        "Element collection has no Key",
        "The element collection '{0}' must declare .Key(...) with the owner foreign key column(s)",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor UnreadableElementBagLambda = new(
        "TORP0202",
        "Element collection mapping lambda cannot be read",
        "The {0} mapping of element collection '{1}' cannot be read: {2}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor UninferableJsonConverter = new(
        "TORP0210",
        "JSON wire shape cannot be inferred statically",
        "'{0}' cannot have nested JSON path descriptors inferred because {1}; use HasKey, Contains, or ContainsJson",
        Category,
        DiagnosticSeverity.Info,
        isEnabledByDefault: true,
        customTags: [PipelineDiagnostic.NonBlockingTag]
    );

    public static readonly DiagnosticDescriptor StaticJsonTypeInfoMetadata = new(
        "TORP0211",
        "Static JsonTypeInfo metadata hides serializer options",
        "'{0}' uses non-context static metadata '{1}', so only root Contains, ContainsJson, IsNull, and IsNotNull descriptors are emitted",
        Category,
        DiagnosticSeverity.Info,
        isEnabledByDefault: true,
        customTags: [PipelineDiagnostic.NonBlockingTag]
    );

    public static readonly DiagnosticDescriptor JsonSchemaLimitReached = new(
        "TORP0212",
        "JSON schema expansion stopped at cycle or limit",
        "'{0}' stopped expanding nested JSON descriptors at '{1}': {2}",
        Category,
        DiagnosticSeverity.Info,
        isEnabledByDefault: true,
        customTags: [PipelineDiagnostic.NonBlockingTag]
    );

    public static readonly DiagnosticDescriptor InvalidJsonAttributeArgument = new(
        "TORP0213",
        "Invalid JSON serialization attribute argument",
        "'{0}' has an unreadable or invalid JSON attribute argument on '{1}': {2}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor JsonDescriptorMemberConflict = new(
        "TORP0214",
        "Nested JSON descriptor member conflicts",
        "Generated JSON descriptor member '{0}' on '{1}' for '{2}' conflicts with {3}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor DuplicateJsonWireName = new(
        "TORP0215",
        "Duplicate JSON wire name",
        "'{0}' has duplicate JSON wire name '{1}' between {2} and {3}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor UnsupportedJsonStringEnum = new(
        "TORP0216",
        "String enum cannot be queried statically",
        "'{0}' omits typed scalar comparison for enum '{1}': {2}",
        Category,
        DiagnosticSeverity.Info,
        isEnabledByDefault: true,
        customTags: [PipelineDiagnostic.NonBlockingTag]
    );

    public static readonly DiagnosticDescriptor DynamicJsonShape = new(
        "TORP0217",
        "JSON type has polymorphic or extension members",
        "'{0}' uses {1}; derived or extension keys are not statically enumerated (use HasKey, Contains, or ContainsJson)",
        Category,
        DiagnosticSeverity.Info,
        isEnabledByDefault: true,
        customTags: [PipelineDiagnostic.NonBlockingTag]
    );

    public static readonly DiagnosticDescriptor UnsupportedJsonLeafType = new(
        "TORP0218",
        "JSON leaf type has no typed comparison descriptor",
        "'{0}' omits a typed descriptor for '{1}' ({2}): {3}",
        Category,
        DiagnosticSeverity.Info,
        isEnabledByDefault: true,
        customTags: [PipelineDiagnostic.NonBlockingTag]
    );

    public static readonly DiagnosticDescriptor JsonDefaultValueOmitted = new(
        "TORP0219",
        "Default value omitted from JSON",
        "'{0}' has WhenWritingDefault on non-nullable value type '{1}' ('{2}'): default values are omitted from JSON, so Eq(default) misses them, IsNull() matches them, and HasKey returns false",
        Category,
        DiagnosticSeverity.Info,
        isEnabledByDefault: true,
        customTags: [PipelineDiagnostic.NonBlockingTag]
    );
}
