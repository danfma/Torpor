using System.Collections.Generic;
using System.Linq;

namespace Torpor.Generators.Mapping;

/// <summary>
/// The descriptor name conflicts of the columns classes of a hierarchy. A conflict is inherited
/// with the columns that make it, so it belongs to the type that declares them, and a descendant
/// keeps only those its own names add.
/// </summary>
internal sealed class HierarchyNameConflicts(EntityMap root, HierarchyModel model)
{
    /// <summary>The conflicts of <paramref name="subtype"/> that no type it inherits from has.</summary>
    public IEnumerable<CriteriaConflict> IntroducedBy(HierarchySubtype subtype) =>
        Of(subtype)
            .Where(conflict =>
                Declares(subtype.DeclaredMembers, conflict) || !IsOfADeclarer(subtype, conflict)
            );

    private bool IsOfADeclarer(HierarchySubtype subtype, CriteriaConflict conflict) =>
        Declares(model.RootMembers, conflict)
            && GeneratedNameConflicts.Criteria(root).Any(other => IsSame(other, conflict))
        || model.Subtypes.Any(other =>
            !ReferenceEquals(other, subtype)
            && Declares(other.DeclaredMembers, conflict)
            && Of(other).Any(found => IsSame(found, conflict))
        );

    // The reader checked the subclass's own columns alone, without the root's composite key.
    private IEnumerable<CriteriaConflict> Of(HierarchySubtype subtype) =>
        GeneratedNameConflicts.Criteria(
            subtype.Mapping.TypeStem,
            root.Identity.Kind == MemberKind.ComponentId,
            GeneratedCodeNames.CriteriaTypeOf(subtype.Mapping.TypeStem),
            subtype.CriteriaColumns
        );

    private static bool Declares(
        IEnumerable<HierarchyMember> declared,
        CriteriaConflict conflict
    ) =>
        declared.Any(member =>
            ReferenceEquals(member.Declaration, conflict.Member)
            || ReferenceEquals(member.Declaration, conflict.Other)
        );

    private static bool IsSame(CriteriaConflict first, CriteriaConflict second) =>
        first.Name == second.Name
        && ReferenceEquals(first.Member, second.Member)
        && ReferenceEquals(first.Other, second.Other);
}
