using System.Collections.Generic;
using System.Linq;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// A hierarchy as its writers read it: the root's members, one class per concrete type, and the
/// names generated code adds. It lays nothing out; <see cref="HierarchyModel"/> already did.
/// </summary>
internal sealed class HierarchyLayout
{
    private readonly HierarchyModel _model;

    public HierarchyLayout(EntityMap map)
    {
        Map = map;
        _model = map.Hierarchy!;
        Root = EmittedEntity.Flat(map);

        var declared = _model
            .Subtypes.Select(subtype =>
                (
                    subtype.HasRows,
                    Members: DeclaredBy(subtype, EmittedOf(subtype.EntityType, subtype.Members))
                        .ToList()
                )
            )
            .ToList();

        Members = Root.Members.Concat(declared.SelectMany(subtype => subtype.Members)).ToList();

        AssociationMembers = Root
            .Members.Concat(
                declared.Where(subtype => subtype.HasRows).SelectMany(subtype => subtype.Members)
            )
            .ToList();

        Types = _model
            .ConcreteTypes.Select(type => new HierarchyType(
                type,
                EmittedOf(type.EntityType, type.Members),
                _model.ReservedPrefix
            ))
            .ToList();

        Collections = _model
            .Collections.Select(collection => new DeclaredAssociation<ICollectionWriter>(
                new CollectionMemberWriter(
                    collection.Collection,
                    collection.DeclaringType,
                    map.Identity
                ),
                collection.DeclaringIdentity
            ))
            .ToList();

        ManyToMany = map
            .ManyToMany.OrderBy(collection => collection.Index)
            .Select(collection => (ICollectionWriter)new ManyToManyMemberWriter(collection, map))
            .ToList();

        ElementCollections = _model
            .ElementCollections.Select(
                element => new DeclaredAssociation<ElementCollectionMemberWriter>(
                    new ElementCollectionMemberWriter(
                        element.Bag,
                        element.DeclaringType,
                        map.Identity
                    ),
                    element.DeclaringIdentity
                )
            )
            .ToList();
    }

    /// <summary>The members whose references have an edge: those of every type that has rows, in shape order.</summary>
    public IReadOnlyList<MemberEmission> AssociationMembers { get; }

    /// <summary>The collections of every type, in the order of their index.</summary>
    public IReadOnlyList<DeclaredAssociation<ICollectionWriter>> Collections { get; }

    /// <summary>The element collections of every type, in the order of their index.</summary>
    public IReadOnlyList<
        DeclaredAssociation<ElementCollectionMemberWriter>
    > ElementCollections { get; }

    /// <summary>
    /// The root's many-to-many collections, in the order of their index: every row has them, for
    /// only the root declares one (ADR-0035).
    /// </summary>
    public IReadOnlyList<ICollectionWriter> ManyToMany { get; }

    /// <summary>Whether some types of the hierarchy have collections others do not.</summary>
    public bool SubtypesDeclareCollections =>
        Collections.Any(collection => collection.DeclaringIdentity != Map.EntityIdentity)
        || ElementCollections.Any(element => element.DeclaringIdentity != Map.EntityIdentity);

    public EntityMap Map { get; }

    /// <summary>The root with its own members alone, which hold the key, the version and the tenant.</summary>
    public EmittedEntity Root { get; }

    /// <summary>Every member of every type, in shape order, each once.</summary>
    public IReadOnlyList<MemberEmission> Members { get; }

    /// <summary>The types that have rows, in type tag order.</summary>
    public IReadOnlyList<HierarchyType> Types { get; }

    /// <summary>Each class of the hierarchy that has rows, with the type a probe of it builds.</summary>
    public IEnumerable<(string EntityType, HierarchyType Probed)> ProbedTypes =>
        _model
            .Subtypes.SelectMany(subtype =>
                Types
                    .Where(type => type.Is(subtype.EntityIdentity))
                    .Take(1)
                    .Select(type => (subtype.EntityType, type))
            )
            .Prepend((Map.EntityType, Types[0]));

    /// <summary>The ordinal of the discriminator, which is the number of root columns.</summary>
    public int DiscriminatorOrdinal => _model.DiscriminatorOrdinal;

    public MappedColumn Discriminator => Map.Discriminator!.Column;

    /// <summary>The snapshot property that says which type the snapshot is of.</summary>
    public string TypeTagProperty => _model.ReservedPrefix + "typeTag";

    /// <summary>Whether any concrete type can bind its full update as column arrays.</summary>
    public bool SupportsUpdateSlices => Types.Any(type => type.Entity.SupportsUpdateSlices);

    /// <summary>The members of a class of the hierarchy, each writer looking up only its class.</summary>
    private EmittedEntity EmittedOf(string entityType, IEnumerable<HierarchyMember> members) =>
        new(
            Map,
            new MemberScope(
                entityType,
                Map.Table.Display,
                members
                    .Select(member => new ScopedMember(member.Member, member.FirstOrdinal))
                    .ToList(),
                Map.EntityType
            )
        );

    private static IEnumerable<MemberEmission> DeclaredBy(
        HierarchySubtype subtype,
        EmittedEntity entity
    )
    {
        var declared = new HashSet<int>(
            subtype.DeclaredMembers.Select(member => member.FirstOrdinal)
        );

        return entity.Members.Where(member => declared.Contains(member.FirstOrdinal));
    }
}

/// <summary>One concrete type of a hierarchy and the names of what is generated for it.</summary>
internal sealed class HierarchyType(
    HierarchyConcreteType model,
    EmittedEntity entity,
    string reservedPrefix
)
{
    public byte Tag => model.Tag;

    public EmittedEntity Entity { get; } = entity;

    public string EntityType => model.EntityType;

    public string EntityName => model.EntityName;

    /// <summary>The discriminator value of the type, as C# writes it.</summary>
    public string DiscriminatorLiteral => model.DiscriminatorLiteral;

    /// <summary>The field that holds the discriminator value as the provider reads it.</summary>
    public string DiscriminatorField => "DiscriminatorValue" + Tag;

    /// <summary>The accessor of the type's constructor.</summary>
    public string Instantiate => $"{reservedPrefix}instantiate{Tag}";

    /// <summary>The private method that does <paramref name="operation"/> for this type.</summary>
    public string Method(string operation) => $"{operation}Type{Tag}";

    /// <summary>Whether this type is, or derives from, the class of that identity.</summary>
    public bool Is(string entityIdentity) => model.ChainIdentities.Contains(entityIdentity);

    /// <summary>Whether a row of this type has the association: it or an ancestor declares it.</summary>
    public bool Has<TWriter>(DeclaredAssociation<TWriter> association) =>
        Is(association.DeclaringIdentity);

    /// <summary><paramref name="expression"/> of the root type, as this type.</summary>
    public string Cast(string expression) => $"({EntityType}){expression}";
}
