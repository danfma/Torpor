using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;

namespace Torpor.Generators.Mapping;

/// <summary>
/// The names generated code gives a mapping's members that would collide: the descriptors of the
/// columns class (TORP0040), the nested JSON path descriptors (TORP0214), and the accessors
/// (TORP0008). The reader checks them first; a composite reference's leaves are named after the
/// target's key only by the resolution (ADR-0026), so the resolution checks the names that involve
/// them, from the same rule.
/// </summary>
internal static class GeneratedNameConflicts
{
    private static readonly ImmutableHashSet<string> ReservedJsonMembers = ImmutableHashSet.Create(
        StringComparer.Ordinal,
        "Contains",
        "ContainsJson",
        "HasKey",
        "HasAnyKey",
        "HasAllKeys",
        "HasElement",
        "HasAnyElement",
        "HasAllElements",
        "Entry",
        "Eq",
        "Ne",
        "Lt",
        "Le",
        "Gt",
        "Ge",
        "In",
        "Like",
        "IsNull",
        "IsNotNull",
        "Asc",
        "Desc",
        "Name",
        "Of",
        "Generated",
        "Shape",
        "Ordinal",
        "__column",
        "__path",
        nameof(Equals),
        nameof(GetHashCode),
        nameof(GetType),
        nameof(ToString),
        nameof(MemberwiseClone),
        "Finalize",
        nameof(ReferenceEquals)
    );

    /// <summary>Deterministic column-qualified class name for a nested JSON descriptor type.</summary>
    public static string JsonDescriptorBaseClassName(
        string columnName,
        string clrTypeIdentity,
        bool isRoot
    )
    {
        var typePart = clrTypeIdentity.StartsWith("global::", StringComparison.Ordinal)
            ? clrTypeIdentity.Substring("global::".Length)
            : clrTypeIdentity;

        var builder = new StringBuilder(columnName.Length + typePart.Length + 12);
        builder.Append(columnName);
        builder.Append('_');

        var lastWasUnderscore = true;

        foreach (var ch in typePart)
        {
            if (char.IsLetterOrDigit(ch))
            {
                builder.Append(ch);
                lastWasUnderscore = false;
            }
            else if (!lastWasUnderscore)
            {
                builder.Append('_');
                lastWasUnderscore = true;
            }
        }

        if (builder[builder.Length - 1] == '_')
        {
            builder.Length--;
        }

        builder.Append(isRoot ? "JsonColumn" : "JsonPath");
        return builder.ToString();
    }

    /// <summary>Allocates a collision-free descriptor class name using <paramref name="usedClassNames"/>.</summary>
    public static string UniqueJsonDescriptorClassName(
        HashSet<string> usedClassNames,
        string columnName,
        string clrTypeIdentity,
        bool isRoot,
        ISet<string>? forbiddenNames = null
    )
    {
        var baseName = JsonDescriptorBaseClassName(columnName, clrTypeIdentity, isRoot);

        if (!(forbiddenNames?.Contains(baseName) ?? false) && usedClassNames.Add(baseName))
        {
            return baseName;
        }

        for (var suffix = 2; ; suffix++)
        {
            var candidate = $"{baseName}_{suffix}";

            if (!(forbiddenNames?.Contains(candidate) ?? false) && usedClassNames.Add(candidate))
            {
                return candidate;
            }
        }
    }

    /// <summary>Checks nested JSON descriptor member names for collisions (TORP0214).</summary>
    public static IEnumerable<JsonMemberConflict> JsonMemberConflicts(
        string enclosingClassName,
        IEnumerable<(string MemberName, string Source)> members
    )
    {
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var (memberName, source) in members)
        {
            if (seen.TryGetValue(memberName, out var first))
            {
                yield return new JsonMemberConflict(memberName, source, $"'{first}'");
            }
            else if (memberName == enclosingClassName)
            {
                yield return new JsonMemberConflict(
                    memberName,
                    source,
                    $"the enclosing descriptor class '{enclosingClassName}'"
                );
            }
            else if (ReservedJsonMembers.Contains(memberName))
            {
                yield return new JsonMemberConflict(
                    memberName,
                    source,
                    $"the reserved descriptor member '{memberName}'"
                );
            }
            else
            {
                seen.Add(memberName, source);
            }
        }
    }

    /// <summary>Each descriptor name that is reserved or taken by an earlier column, in physical order.</summary>
    public static IEnumerable<CriteriaConflict> Criteria(EntityMap map) =>
        Criteria(
            map.TypeStem,
            map.Identity.Kind == MemberKind.ComponentId,
            map.CriteriaType,
            map.CriteriaColumns
        );

    /// <summary>Each descriptor name of a subclass (or chain) that is reserved or taken by an earlier column.</summary>
    public static IEnumerable<CriteriaConflict> Criteria(
        string typeStem,
        bool hasComponentId,
        string criteriaType,
        IEnumerable<CriteriaColumn> criteriaColumns
    )
    {
        var names = new Dictionary<string, (string Source, MemberMap Member)>(
            StringComparer.Ordinal
        );
        var reserved = GeneratedCodeNames.ReservedCriteriaNames(typeStem, hasComponentId);

        foreach (var criteria in criteriaColumns)
        {
            var name = criteria.Name;
            var member = criteria.Member;
            var source =
                member.FieldName
                + (
                    member.IsComponent ? "." + criteria.Column.FieldName
                    : IsComposite(member) ? "." + criteria.Column.Name
                    : ""
                );

            if (names.TryGetValue(name, out var first))
            {
                yield return new CriteriaConflict(
                    name,
                    member,
                    source,
                    first.Member,
                    $"'{first.Source}'"
                );
            }
            else if (reserved.Contains(name))
            {
                yield return new CriteriaConflict(
                    name,
                    member,
                    source,
                    null,
                    $"the generated member '{name}' of {criteriaType}; rename the member (or its mapping field) so its name is not '{name}'"
                );
            }
            else
            {
                names.Add(name, (source, member));
            }
        }
    }

    /// <summary>Each group of accessor names that are equal ignoring case, with the members that generate them.</summary>
    public static IEnumerable<AccessorConflict> Accessors(
        IEnumerable<MemberMap> members,
        IEnumerable<CollectionMap> collections,
        IEnumerable<ElementBagMap>? elementCollections = null,
        IEnumerable<ManyToManyMap>? manyToMany = null
    ) =>
        members
            .SelectMany(member =>
                member.AccessorNames.Select(name => (Name: name, Member: (MemberMap?)member))
            )
            .Concat(
                collections.SelectMany(collection =>
                    collection.AccessorNames.Select(name => (Name: name, Member: (MemberMap?)null))
                )
            )
            .Concat(
                (elementCollections ?? []).SelectMany(bag =>
                    bag.AccessorNames.Select(name => (Name: name, Member: (MemberMap?)null))
                )
            )
            .Concat(
                (manyToMany ?? []).Select(collection =>
                    (Name: collection.Name, Member: (MemberMap?)null)
                )
            )
            .GroupBy(pair => pair.Name, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => new AccessorConflict(
                [.. group.Select(pair => pair.Name)],
                [.. group.Select(pair => pair.Member).OfType<MemberMap>()]
            ));

    /// <summary>Whether a member is a composite reference, whose leaves only the resolution names.</summary>
    public static bool IsComposite(MemberMap member) => member.Reference is { IsComposite: true };
}

/// <summary>A descriptor name of <paramref name="Member"/> that is reserved or already <paramref name="Other"/>'s.</summary>
internal sealed record CriteriaConflict(
    string Name,
    MemberMap Member,
    string Source,
    MemberMap? Other,
    string Against
);

/// <summary>A nested JSON descriptor member that conflicts with a sibling, reserved name, or class name (TORP0214).</summary>
internal sealed record JsonMemberConflict(string MemberName, string Source, string Against);

/// <summary>Accessor names equal ignoring case, and the members whose accessors they are.</summary>
internal sealed record AccessorConflict(
    IReadOnlyList<string> Names,
    IReadOnlyList<MemberMap> Members
);
