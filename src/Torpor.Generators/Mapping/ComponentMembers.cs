using System.Collections.Generic;
using System.Linq;

namespace Torpor.Generators.Mapping;

/// <summary>Which of the members of a mapping are mapped as components.</summary>
internal static class ComponentMembers
{
    /// <summary>
    /// The types of the component members among <paramref name="members"/>, never a provider type,
    /// which is stored as a value of its own. A type that two members have is listed twice.
    /// </summary>
    public static IEnumerable<string> ComponentTypesOf(IEnumerable<MemberMap> members) =>
        members
            .Where(member => member.IsComponent && !member.IsProviderType)
            .Select(member => member.FieldType);
}
