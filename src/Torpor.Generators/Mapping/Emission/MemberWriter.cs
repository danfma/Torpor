using System.Linq;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>Picks the writer for each member shape.</summary>
internal static class MemberWriter
{
    public static IMemberWriter For(MemberMap member, EntityMap map) =>
        member.Kind switch
        {
            MemberKind.Component or MemberKind.ComponentId => new ComponentMemberWriter(member),
            MemberKind.Reference => new ReferenceMemberWriter(
                member,
                map,
                ProbesItsType(member, map)
            ),
            _ => new ScalarMemberWriter(member),
        };

    /// <summary>
    /// Whether the member is the first of its mapping whose reference is of its closed type: the
    /// probe of ADR-0022 runs once per reference type and mapping, not once per member.
    /// </summary>
    private static bool ProbesItsType(MemberMap member, EntityMap map) =>
        member.Reference!.IsKeyOnly
        || map.References.First(other =>
            !other.Reference!.IsKeyOnly
            && other.Reference.States!.ReferenceType == member.Reference.States!.ReferenceType
        ) == member;
}
