using System.Collections.Generic;
using Torpor.Sql;

namespace Torpor.Sessions.Associations;

/// <summary>
/// The many-to-one references a member of a collection holds to the collection's owner, over a
/// table-per-hierarchy by the types that declare them (ADR-0034, §4.2).
/// </summary>
internal static class OwnerReferences
{
    /// <summary>
    /// The columns of the references that write the key of an inverse collection: the reference
    /// points at the owner (or a base of the type declaring the collection, within one hierarchy)
    /// and every member of the collection has it.
    /// </summary>
    public static List<KeyColumns> WritingColumns(
        EntityModel child,
        EntityModel owner,
        OneToManyEdge edge,
        HierarchyRoots roots
    )
    {
        var columns = new List<KeyColumns>();

        foreach (var reference in child.Associations.ManyToOne)
        {
            if (
                roots.RootOf(reference.Target) == owner.EntityType
                && edge.Field.EntityType.IsAssignableTo(reference.Target)
                && (
                    reference.DeclaringType is not { } declaring
                    || edge.Child.IsAssignableTo(declaring)
                )
            )
            {
                columns.Add(reference.Columns);
            }
        }

        return columns;
    }

    /// <summary>
    /// Whether a member of a key-owning collection also references its owner's hierarchy. A
    /// reference only a sibling of the member declares is not one of its members.
    /// </summary>
    public static bool Any(
        EntityModel child,
        EntityModel owner,
        OneToManyEdge edge,
        HierarchyRoots roots
    )
    {
        foreach (var reference in child.Associations.ManyToOne)
        {
            if (
                roots.RootOf(reference.Target) == owner.EntityType
                && (
                    reference.DeclaringType is not { } declaring
                    || edge.Child.IsAssignableTo(declaring)
                    || declaring.IsAssignableTo(edge.Child)
                )
            )
            {
                return true;
            }
        }

        return false;
    }
}
