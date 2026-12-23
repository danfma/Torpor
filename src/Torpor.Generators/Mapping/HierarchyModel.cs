using System;
using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping;

/// <summary>
/// The resolved layout of a table-per-hierarchy mapping (ADR-0034, Section 3.1), kept on the root
/// mapping. <see cref="Of"/> is the one place that orders the columns and assigns the type tags: the
/// root's columns, the discriminator, then the columns of each subtype in canonical metadata-name
/// order. Only strings, numbers and member maps, so the pipeline compares it by value.
/// </summary>
/// <param name="ReservedPrefix">
/// Starts every name generated code adds beside the members of the user. No member of the root
/// starts with it, so none of those names can collide.
/// </param>
/// <param name="DiscriminatorOrdinal">The shape ordinal of the discriminator, after the root's columns.</param>
/// <param name="RootMembers">The root's own members at their ordinals.</param>
/// <param name="Subtypes">Every mapped subtype, abstract ones included, in canonical order.</param>
/// <param name="ConcreteTypes">The types that have rows, in type tag order.</param>
/// <param name="Collections">The collections of every type, in the order of their index.</param>
/// <param name="ElementCollections">The element collections of every type, in the order of their index.</param>
internal sealed record HierarchyModel(
    string ReservedPrefix,
    int DiscriminatorOrdinal,
    EquatableArray<HierarchyMember> RootMembers,
    EquatableArray<HierarchySubtype> Subtypes,
    EquatableArray<HierarchyConcreteType> ConcreteTypes,
    EquatableArray<HierarchyCollection> Collections,
    EquatableArray<HierarchyElementCollection> ElementCollections
)
{
    /// <summary>The members every subtype declares, each once, in shape order.</summary>
    public IEnumerable<HierarchyMember> SubtypeMembers =>
        Subtypes.SelectMany(subtype => subtype.DeclaredMembers);

    /// <summary>
    /// The columns of the shape in shape order, the order the ordinals of the members count in: the
    /// root's, <paramref name="discriminator"/> at <see cref="DiscriminatorOrdinal"/>, then those of
    /// the subtypes.
    /// </summary>
    public IEnumerable<MappedColumn> ShapeColumns(MappedColumn discriminator) =>
        RootMembers
            .SelectMany(member => member.Declaration.Columns)
            .Append(discriminator)
            .Concat(SubtypeMembers.SelectMany(member => member.Declaration.Columns));

    /// <summary>
    /// Lays out the hierarchy of <paramref name="root"/>. Each entry of <paramref name="chains"/> is
    /// one subtype in canonical order: its ancestors below the root, then itself.
    /// </summary>
    public static HierarchyModel Of(
        EntityMap root,
        IReadOnlyList<IReadOnlyList<SubclassMap>> chains
    )
    {
        var prefix = PrefixFreeIn(root);
        var discriminatorOrdinal = root.Columns.Count();
        var rootMembers = RootMembersOf(root);
        var associations = new HierarchyAssociations(root, prefix);

        var declared = DeclaredMembersOf(chains, associations, discriminatorOrdinal + 1);

        var subtypes = SubtypesOf(
            chains,
            root.EntityIdentity,
            rootMembers,
            declared,
            root.DiscriminatorValue is not null
        );

        return new HierarchyModel(
            prefix,
            discriminatorOrdinal,
            EquatableArray.From(rootMembers),
            EquatableArray.From(subtypes),
            EquatableArray.From(ConcreteTypesOf(root, rootMembers, chains, subtypes)),
            EquatableArray.From(associations.Collections),
            EquatableArray.From(associations.ElementCollections)
        );
    }

    private static List<HierarchyMember> RootMembersOf(EntityMap root) =>
        root
            .Members.Select(member => new HierarchyMember(
                member,
                member.Name,
                root.PhysicalOrdinalOf(member)
            ))
            .ToList();

    /// <summary>
    /// The members each subtype declares, by its identity, at the ordinals after the discriminator.
    /// Each is renamed after its subtype, so siblings may declare the same field.
    /// </summary>
    private static Dictionary<string, List<HierarchyMember>> DeclaredMembersOf(
        IReadOnlyList<IReadOnlyList<SubclassMap>> chains,
        HierarchyAssociations associations,
        int firstOrdinal
    )
    {
        var declared = new Dictionary<string, List<HierarchyMember>>(StringComparer.Ordinal);
        var ordinal = firstOrdinal;

        for (var index = 0; index < chains.Count; index++)
        {
            var subclass = chains[index][chains[index].Count - 1];
            var members = new List<HierarchyMember>(subclass.Members.Count);

            // No row is of a type with nothing concrete below it, so nothing loads what it declares.
            var own = HasRows(subclass, chains)
                ? associations.Number(subclass, index)
                : subclass.Members.ToList();

            foreach (var member in own)
            {
                members.Add(
                    new HierarchyMember(member, associations.NameIn(index, member.Name), ordinal)
                );

                ordinal += member.Columns.Count;
            }

            declared.Add(subclass.EntityIdentity, members);
        }

        return declared;
    }

    private static bool HasRows(
        SubclassMap subtype,
        IReadOnlyList<IReadOnlyList<SubclassMap>> chains
    ) => ValuesBelow(subtype, chains).Any();

    private static List<HierarchySubtype> SubtypesOf(
        IReadOnlyList<IReadOnlyList<SubclassMap>> chains,
        string rootIdentity,
        List<HierarchyMember> rootMembers,
        Dictionary<string, List<HierarchyMember>> declared,
        bool rootIsConcrete
    ) =>
        chains
            .Select(chain =>
            {
                var subclass = chain[chain.Count - 1];

                var members = rootMembers
                    .Concat(chain.SelectMany(node => declared[node.EntityIdentity]))
                    .OrderBy(member => member.FirstOrdinal);

                return new HierarchySubtype(
                    subclass.EntityIdentity,
                    subclass.EntityType,
                    subclass.IsAbstract,
                    EquatableArray.From(declared[subclass.EntityIdentity]),
                    EquatableArray.From(members),
                    EquatableArray.From(ValuesBelow(subclass, chains)),
                    new SubtypeMappingNames(
                        subclass.Namespace,
                        subclass.TypeStem,
                        subclass.MappingMetadataName,
                        subclass.MappingIsPublic && subclass.EntityIsPublic
                    ),
                    EquatableArray.From(
                        chain.Select(node => node.EntityIdentity).Prepend(rootIdentity)
                    ),
                    ProbeTagOf(subclass, chains, rootIsConcrete)
                );
            })
            .ToList();

    private static bool HasRowsOfItsOwn(SubclassMap subtype) =>
        !subtype.IsAbstract && subtype.DiscriminatorValue is not null;

    /// <summary>The discriminator values of the concrete types in the subtree of a subtype.</summary>
    private static IEnumerable<string> ValuesBelow(
        SubclassMap subtype,
        IReadOnlyList<IReadOnlyList<SubclassMap>> chains
    ) =>
        chains
            .Where(chain => chain.Any(node => node.EntityIdentity == subtype.EntityIdentity))
            .Select(chain => chain[chain.Count - 1])
            .Where(HasRowsOfItsOwn)
            .Select(node => node.DiscriminatorValue!.LiteralExpression);

    /// <summary>
    /// The tag of the first concrete type in the subtree of a subtype, in the order
    /// <see cref="ConcreteTypesOf"/> assigns them: what a startup probe of the subtype builds.
    /// </summary>
    private static byte? ProbeTagOf(
        SubclassMap subtype,
        IReadOnlyList<IReadOnlyList<SubclassMap>> chains,
        bool rootIsConcrete
    )
    {
        var tag = rootIsConcrete ? 1 : 0;

        foreach (var chain in chains)
        {
            var node = chain[chain.Count - 1];

            if (!HasRowsOfItsOwn(node))
            {
                continue;
            }

            if (chain.Any(ancestor => ancestor.EntityIdentity == subtype.EntityIdentity))
            {
                return (byte)tag;
            }

            tag++;
        }

        return null;
    }

    /// <summary>
    /// The types with rows and their tags: a concrete root first, which is the one that names a
    /// discriminator value (TORP0154, TORP0155), then the concrete subtypes in canonical order.
    /// </summary>
    private static List<HierarchyConcreteType> ConcreteTypesOf(
        EntityMap root,
        List<HierarchyMember> rootMembers,
        IReadOnlyList<IReadOnlyList<SubclassMap>> chains,
        List<HierarchySubtype> subtypes
    )
    {
        var concrete = new List<HierarchyConcreteType>();

        if (root.DiscriminatorValue is { } rootValue)
        {
            concrete.Add(
                new HierarchyConcreteType(
                    0,
                    root.EntityType,
                    root.EntityName,
                    rootValue.LiteralExpression,
                    EquatableArray.From(rootMembers)
                )
            );
        }

        for (var index = 0; index < chains.Count; index++)
        {
            var subclass = chains[index][chains[index].Count - 1];

            if (!HasRowsOfItsOwn(subclass) || subclass.DiscriminatorValue is not { } value)
            {
                continue;
            }

            concrete.Add(
                new HierarchyConcreteType(
                    (byte)concrete.Count,
                    subclass.EntityType,
                    subclass.EntityName,
                    value.LiteralExpression,
                    subtypes[index].Members
                )
            );
        }

        return concrete;
    }

    private static string PrefixFreeIn(EntityMap root)
    {
        var names = root
            .Members.SelectMany(member => member.AccessorNames)
            .Concat(root.Collections.SelectMany(collection => collection.AccessorNames))
            .Concat(root.ElementCollections.SelectMany(bag => bag.AccessorNames))
            .ToList();

        var prefix = "__";

        while (names.Exists(name => name.StartsWith(prefix, StringComparison.Ordinal)))
        {
            prefix += "_";
        }

        return prefix;
    }
}

/// <summary>A subtype of a hierarchy, abstract or not.</summary>
/// <param name="EntityIdentity">The identity its <see cref="SubclassMap"/> has.</param>
/// <param name="EntityType">The class, as generated code names it.</param>
/// <param name="IsAbstract">Whether no row is of this type.</param>
/// <param name="DeclaredMembers">The members the subtype declares itself.</param>
/// <param name="Members">Every member of the subtype, inherited ones included, in ordinal order.</param>
/// <param name="DiscriminatorLiterals">
/// The values of the concrete types in its subtree, as C# writes them; none for an abstract class
/// with nothing concrete below it.
/// </param>
/// <param name="Mapping">The names of its mapping.</param>
/// <param name="ChainIdentities">The identities of its ancestors below the root, then its own.</param>
/// <param name="ProbeTag">The type tag a startup probe of the subtype builds an instance of, or <see langword="null"/> when nothing concrete is one.</param>
internal sealed record HierarchySubtype(
    string EntityIdentity,
    string EntityType,
    bool IsAbstract,
    EquatableArray<HierarchyMember> DeclaredMembers,
    EquatableArray<HierarchyMember> Members,
    EquatableArray<string> DiscriminatorLiterals,
    SubtypeMappingNames Mapping,
    EquatableArray<string> ChainIdentities,
    byte? ProbeTag
)
{
    /// <summary>
    /// Whether a row can be of the subtype, which is when it is registered and has columns. An
    /// abstract class with nothing concrete below it has none (TORP0168).
    /// </summary>
    public bool HasRows => DiscriminatorLiterals.Count > 0;

    /// <summary>The columns a query of the subtype names, inherited ones included, at their ordinals.</summary>
    public IEnumerable<CriteriaColumn> CriteriaColumns =>
        Members.SelectMany(member =>
            member.Declaration.Columns.Select(
                (column, offset) =>
                    CriteriaColumn.Of(
                        new PhysicalColumn(member.Declaration, column, member.FirstOrdinal + offset)
                    )
            )
        );
}

/// <summary>What the code generated for one subtype is named after.</summary>
/// <param name="Namespace">The namespace of its mapping.</param>
/// <param name="TypeStem">The stem of its generated type names.</param>
/// <param name="MappingMetadataName">The CLR metadata name of its mapping, which names its files.</param>
/// <param name="IsPublic">Whether both the mapping and the class are public.</param>
internal sealed record SubtypeMappingNames(
    string? Namespace,
    string TypeStem,
    string MappingMetadataName,
    bool IsPublic
);

/// <summary>A member of a type of a hierarchy at the shape ordinal of its first column.</summary>
/// <param name="Declaration">The member as its mapping declares it, under the name the user gave it.</param>
/// <param name="GeneratedName">
/// The name generated persistence code gives it, which no sibling shares; the declared one for a
/// member of the root.
/// </param>
/// <param name="FirstOrdinal">The shape ordinal of its first column.</param>
internal sealed record HierarchyMember(
    MemberMap Declaration,
    string GeneratedName,
    int FirstOrdinal
)
{
    /// <summary>The member as generated persistence code names it.</summary>
    public MemberMap Member => Declaration with { Name = GeneratedName };
}

/// <summary>
/// A type of a hierarchy that has rows: its type tag, its discriminator value as C# writes it, and
/// every member it has, inherited ones included, in ordinal order.
/// </summary>
internal sealed record HierarchyConcreteType(
    byte Tag,
    string EntityType,
    string EntityName,
    string DiscriminatorLiteral,
    EquatableArray<HierarchyMember> Members
);
