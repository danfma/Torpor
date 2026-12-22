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
/// <param name="Subtypes">Every mapped subtype, abstract ones included, in canonical order.</param>
/// <param name="ConcreteTypes">The types that have rows, in type tag order.</param>
internal sealed record HierarchyModel(
    string ReservedPrefix,
    EquatableArray<HierarchySubtype> Subtypes,
    EquatableArray<HierarchyConcreteType> ConcreteTypes
)
{
    /// <summary>The members of every subtype in shape order, under the names generated code gives them.</summary>
    public IEnumerable<HierarchyMember> SubtypeMembers =>
        Subtypes.SelectMany(subtype => subtype.Members);

    /// <summary>
    /// Lays out the hierarchy of <paramref name="root"/>. Each entry of <paramref name="chains"/> is
    /// one subtype in canonical order: its ancestors below the root, then itself. A member of a
    /// subtype is renamed after its subtype, so siblings may declare the same field.
    /// </summary>
    public static HierarchyModel Of(
        EntityMap root,
        bool isRootAbstract,
        IReadOnlyList<IReadOnlyList<SubclassMap>> chains
    )
    {
        var prefix = PrefixFreeIn(root);

        // The discriminator takes the ordinal after the root's columns.
        var ordinal = root.Columns.Count() + 1;
        var subtypes = new List<HierarchySubtype>(chains.Count);
        var membersOf = new Dictionary<string, List<HierarchyMember>>(StringComparer.Ordinal);

        for (var index = 0; index < chains.Count; index++)
        {
            var subclass = chains[index][chains[index].Count - 1];
            var members = new List<HierarchyMember>(subclass.Members.Count);

            foreach (var member in subclass.Members)
            {
                var renamed = member with { Name = $"{prefix}s{index}_{member.Name}" };

                members.Add(new HierarchyMember(renamed, ordinal));
                ordinal += member.Columns.Count;
            }

            membersOf.Add(subclass.EntityIdentity, members);
            subtypes.Add(
                new HierarchySubtype(
                    subclass.EntityType,
                    subclass.IsAbstract,
                    EquatableArray.From(members)
                )
            );
        }

        var concrete = new List<HierarchyConcreteType>();

        if (!isRootAbstract && root.DiscriminatorValue is { } rootValue)
        {
            concrete.Add(
                new HierarchyConcreteType(
                    0,
                    root.EntityType,
                    root.EntityName,
                    rootValue.LiteralExpression,
                    default
                )
            );
        }

        foreach (var chain in chains)
        {
            var subclass = chain[chain.Count - 1];

            if (subclass.IsAbstract || subclass.DiscriminatorValue is not { } value)
            {
                continue;
            }

            var inherited = chain
                .SelectMany(node => membersOf[node.EntityIdentity])
                .OrderBy(member => member.FirstOrdinal);

            concrete.Add(
                new HierarchyConcreteType(
                    (byte)concrete.Count,
                    subclass.EntityType,
                    subclass.EntityName,
                    value.LiteralExpression,
                    EquatableArray.From(inherited)
                )
            );
        }

        return new HierarchyModel(
            prefix,
            EquatableArray.From(subtypes),
            EquatableArray.From(concrete)
        );
    }

    private static string PrefixFreeIn(EntityMap root)
    {
        var names = root.Members.SelectMany(member => member.AccessorNames).ToList();
        var prefix = "__";

        while (names.Exists(name => name.StartsWith(prefix, StringComparison.Ordinal)))
        {
            prefix += "_";
        }

        return prefix;
    }
}

/// <summary>A subtype of a hierarchy and the members it declares itself.</summary>
internal sealed record HierarchySubtype(
    string EntityType,
    bool IsAbstract,
    EquatableArray<HierarchyMember> Members
);

/// <summary>A member of a subtype at the shape ordinal of its first column.</summary>
internal sealed record HierarchyMember(MemberMap Member, int FirstOrdinal);

/// <summary>
/// A type of a hierarchy that has rows: its type tag, its discriminator value as C# writes it, and
/// the members it has below the root, its own and inherited, in ordinal order.
/// </summary>
internal sealed record HierarchyConcreteType(
    byte Tag,
    string EntityType,
    string EntityName,
    string DiscriminatorLiteral,
    EquatableArray<HierarchyMember> Members
);
