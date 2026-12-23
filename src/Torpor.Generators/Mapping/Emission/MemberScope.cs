using System.Collections.Generic;
using System.Linq;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// The class the member writers work in: every member it has at its shape ordinal, which is where a
/// writer looks up the other members of the class. For a flat mapping it is the mapping itself; a
/// table-per-hierarchy mapping has one per class, inherited members included.
/// </summary>
internal sealed class MemberScope(
    string entityType,
    string table,
    IReadOnlyList<ScopedMember> members,
    string? hierarchyRootType = null
)
{
    /// <summary>The class, as generated code names it.</summary>
    public string EntityType { get; } = entityType;

    /// <summary>The root of the hierarchy the class is in, or <see langword="null"/> for a flat mapping.</summary>
    public string? HierarchyRootType { get; } = hierarchyRootType;

    /// <summary>The table, as the messages of generated code name it.</summary>
    public string Table { get; } = table;

    /// <summary>The members of the class in ordinal order.</summary>
    public IReadOnlyList<ScopedMember> Members { get; } = members;

    /// <summary>The many-to-one members, ordered by their reference index (ADR-0008).</summary>
    public IEnumerable<MemberMap> References =>
        Members
            .Select(member => member.Member)
            .Where(member => member.IsReference)
            .OrderBy(member => member.Reference!.Index);

    public IEnumerable<PhysicalColumn> PhysicalColumns =>
        Members.SelectMany(member =>
            member.Member.Columns.Select(
                (column, index) =>
                    new PhysicalColumn(member.Member, column, member.FirstOrdinal + index)
            )
        );

    /// <summary>The scope of a mapping's own members.</summary>
    public static MemberScope Of(EntityMap map) =>
        new(
            map.EntityType,
            map.Table.Display,
            map.Members.Select(member => new ScopedMember(member, map.PhysicalOrdinalOf(member)))
                .ToList()
        );
}

/// <summary>A member and the shape ordinal of its first column.</summary>
internal sealed record ScopedMember(MemberMap Member, int FirstOrdinal);
