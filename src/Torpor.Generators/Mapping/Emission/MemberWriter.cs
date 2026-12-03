namespace Torpor.Generators.Mapping.Emission;

/// <summary>Picks the writer for each member shape.</summary>
internal static class MemberWriter
{
    public static IMemberWriter For(MemberMap member) =>
        member.IsComponent ? new ComponentMemberWriter(member) : new ScalarMemberWriter(member);
}
