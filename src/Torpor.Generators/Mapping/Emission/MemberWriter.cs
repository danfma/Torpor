namespace Torpor.Generators.Mapping.Emission;

/// <summary>Picks the writer for each member shape.</summary>
internal static class MemberWriter
{
    public static IMemberWriter For(MemberMap member) =>
        member.Kind switch
        {
            MemberKind.Component or MemberKind.ComponentId => new ComponentMemberWriter(member),
            MemberKind.Reference => new ReferenceMemberWriter(member),
            _ => new ScalarMemberWriter(member),
        };
}
