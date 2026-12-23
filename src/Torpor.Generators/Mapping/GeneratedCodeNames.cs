using System;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;

namespace Torpor.Generators.Mapping;

/// <summary>
/// The contract between reading and emission: the names the generated code writes. Only
/// <see cref="ReservedMemberNames"/> is forbidden to mapped members: accessors live in the nested
/// <c>Accessors</c> class and snapshot properties in the snapshot struct, so the helpers of the
/// persistence class (<c>ProbeField</c>, <c>FromProvider</c>, <c>CachedShape</c>, ...) and the registry never collide
/// with them and must not be added to that set.
/// </summary>
internal static class GeneratedCodeNames
{
    /// <summary>Nested class of the persistence type that holds the <c>[UnsafeAccessor]</c> declarations.</summary>
    public const string AccessorsClass = "Accessors";

    /// <summary>Accessor of the entity's parameterless constructor.</summary>
    public const string Instantiate = "Instantiate";

    /// <summary>Helper of <c>Verify()</c> that checks one field accessor.</summary>
    public const string ProbeField = "ProbeField";

    /// <summary>Helper of <c>Verify()</c> that checks the constructor accessor.</summary>
    public const string ProbeConstructor = "ProbeConstructor";

    /// <summary>Helper of hydration that calls a value converter.</summary>
    public const string FromProvider = "FromProvider";

    /// <summary>
    /// The same helper in the columns class, where a field could give a member the name
    /// <see cref="FromProvider"/>. A backing-field name keeps its underscores, so this name is reserved too.
    /// </summary>
    public const string ColumnReadHelper = "__FromProvider";

    /// <summary>Helper of parameter binding that calls a value converter.</summary>
    public const string ToProvider = "ToProvider";

    /// <summary>The member of a generated columns class that gives the entity's table as a mapped name.</summary>
    public const string MappedTable = "Table";

    /// <summary>The member of a generated columns class that gives every column as a mapped name.</summary>
    public const string MappedColumns = "All";

    /// <summary>The reader parameter of the generated <c>ReadId</c> and <c>Hydrate</c>.</summary>
    public const string ReaderParameter = "reader";

    /// <summary>The column-map parameter of the generated <c>ReadId</c> and <c>Hydrate</c>.</summary>
    public const string ColumnsParameter = "columns";

    /// <summary>
    /// Prefix of the local that holds a column's reader ordinal: <c>ordinal3</c> for shape ordinal 3.
    /// </summary>
    public const string OrdinalLocalPrefix = "ordinal";

    /// <summary>Private static field of the persistence class that holds its <c>EntityShape</c>.</summary>
    public const string CachedShape = "CachedShape";

    /// <summary>Private static field of the persistence class that holds its <c>ColumnDefinition</c>s (ADR-0029).</summary>
    public const string CachedColumnDefinitions = "CachedColumnDefinitions";

    /// <summary>Suffix of the accessor of a reference's key as it is written, the member name plus this.</summary>
    public const string ReferenceKey = "Key";

    /// <summary>The suffix of a composite reference's key as it is written, checked against its shared columns (ADR-0026).</summary>
    public const string ReferenceWrittenKey = "WrittenKey";

    /// <summary>The suffix of the reader of one leaf of a composite reference's written key (ADR-0026).</summary>
    public const string ReferenceWrittenLeaf = "Written";

    /// <summary>The whole-key criterion of a composite identifier (ADR-0026, Decision 6).</summary>
    public const string IdentifierEquality = "IdEq";

    /// <summary>Suffix of the accessor that reads the key of a key-only reference, which the reference's field hands to the session.</summary>
    public const string ReferenceReadKey = "ReadKey";

    /// <summary>Suffix of the accessor that writes a loaded target into a reference, which the reference's field hands to the session.</summary>
    public const string ReferenceWriteTarget = "WriteTarget";

    /// <summary>The method of a persistence that builds a new instance of its entity for the startup probe of a reference type that targets it.</summary>
    public const string ProbeInstance = "InstantiateForProbe";

    /// <summary>Helper of <c>Verify()</c> that checks the shape of one reference type.</summary>
    public const string ProbeReference = "ProbeReference";

    /// <summary>Suffix of the accessor of the identifier field of a reference's target.</summary>
    public const string ReferenceTargetId = "TargetId";

    /// <summary>Suffix of the accessor of the child's field that holds the key of a collection's owner: the member name plus this.</summary>
    public const string CollectionInverse = "Inverse";

    /// <summary>Suffix of the accessor that writes the owner a collection loaded into the reference of a child.</summary>
    public const string CollectionOwnerWrite = "WriteOwner";

    /// <summary>Suffix of the accessor that reads the key a child's back-reference holds.</summary>
    public const string CollectionBackReference = "BackReference";

    /// <summary>Private static field of the persistence class that holds its <c>EntityAssociations</c>, when it has any.</summary>
    public const string CachedAssociations = "CachedAssociations";

    /// <summary>Suffix of the snapshot struct: <c>Order</c> gives <c>OrderSnapshot</c>.</summary>
    public const string SnapshotSuffix = "Snapshot";

    /// <summary>Suffix of the persistence class: <c>Order</c> gives <c>OrderPersistence</c>.</summary>
    public const string PersistenceSuffix = "Persistence";

    public const string CriteriaSuffix = "Columns";

    /// <summary>Suffix of the association descriptors: <c>Order</c> gives <c>OrderAssociations</c> (ADR-0017).</summary>
    public const string AssociationsSuffix = "Associations";

    /// <summary>The per-assembly class with <c>AddTo(MappingCatalog)</c> and <c>VerifyAll()</c>.</summary>
    public const string Registry = "TorporMappings";

    private static readonly ImmutableArray<string> ObjectMembers =
    [
        nameof(Equals),
        nameof(GetHashCode),
        nameof(GetType),
        nameof(ToString),
        nameof(MemberwiseClone),
        "Finalize",
        nameof(ReferenceEquals),
    ];

    public static string SnapshotTypeOf(string typeStem) => typeStem + SnapshotSuffix;

    public static string PersistenceTypeOf(string typeStem) => typeStem + PersistenceSuffix;

    public static string CriteriaTypeOf(string typeStem) => typeStem + CriteriaSuffix;

    public static string AssociationsTypeOf(string typeStem) => typeStem + AssociationsSuffix;

    public static ImmutableHashSet<string> ReservedCriteriaNames(
        string typeStem,
        bool compositeIdentity = false
    )
    {
        var reserved = ImmutableHashSet.Create(
            StringComparer.Ordinal,
            CriteriaTypeOf(typeStem),
            ToProvider,
            ColumnReadHelper,
            MappedTable,
            MappedColumns
        );

        return compositeIdentity ? reserved.Add(IdentifierEquality) : reserved;
    }

    /// <summary>
    /// Names no accessor may take: an accessor named after the class that declares it, after the
    /// constructor accessor, after a generated type or after an <see cref="object"/> member would not
    /// compile or would hide the inherited member.
    /// </summary>
    public static ImmutableHashSet<string> ReservedMemberNames(string typeStem) =>
        ImmutableHashSet
            .Create(StringComparer.Ordinal, [.. ObjectMembers])
            .Union([
                AccessorsClass,
                Instantiate,
                SnapshotTypeOf(typeStem),
                PersistenceTypeOf(typeStem),
            ]);

    /// <summary>
    /// The assembly name made a valid namespace (invalid characters become <c>_</c>), so each
    /// assembly keeps its own registry even when <c>InternalsVisibleTo</c> joins two of them.
    /// </summary>
    public static string NamespaceOf(string? assemblyName) =>
        string.Join(".", (assemblyName ?? "").Split('.').Select(IdentifierOf));

    private static string IdentifierOf(string part)
    {
        var characters = part.Select(character =>
                char.IsLetterOrDigit(character) || character == '_' ? character : '_'
            )
            .ToArray();

        var identifier = new string(characters);

        var needsPrefix =
            identifier.Length == 0
            || char.IsDigit(identifier[0])
            || SyntaxFacts.GetKeywordKind(identifier) != SyntaxKind.None;

        return needsPrefix ? "_" + identifier : identifier;
    }

    /// <summary>A generated type with its namespace, as other generated code names it.</summary>
    public static string Qualified(string? @namespace, string type) =>
        @namespace is null ? $"global::{type}" : $"global::{@namespace}.{type}";
}
