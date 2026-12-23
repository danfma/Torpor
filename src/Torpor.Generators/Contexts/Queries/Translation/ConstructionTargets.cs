using System;
using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Contexts.Queries.Language;
using Torpor.Generators.Projections;

namespace Torpor.Generators.Contexts.Queries.Translation;

/// <summary>Matches the arguments of a <c>new</c> to the members of the class it creates.</summary>
/// <param name="construction">The <c>new</c> as written.</param>
/// <param name="type">The class it creates.</param>
/// <param name="refuse">Reports a mismatch at a position of the query's text.</param>
internal sealed class ConstructionTargets(
    ConstructionSelection construction,
    ProjectedType type,
    Action<TextRange, string> refuse
)
{
    /// <summary>Each argument with the member it fills, or null after the mismatch.</summary>
    public IReadOnlyList<(SelectedArgument Argument, ProjectedMember Member)>? Find() =>
        construction.IsNamed ? Named() : Positional();

    /// <summary>The constructor parameters the arguments go to, by position.</summary>
    private List<(SelectedArgument Argument, ProjectedMember Member)>? Positional()
    {
        var parameters = type.Members.Where(member => member.Role.IsParameter).ToList();
        var count = construction.Arguments.Count;

        var targets = construction
            .Arguments.Zip(parameters, (argument, member) => (Argument: argument, Member: member))
            .ToList();

        var missing = type
            .Members.Where(member => member.IsNeeded)
            .Except(targets.Select(target => target.Member));

        if (count <= parameters.Count && !missing.Any())
        {
            return targets;
        }

        var taken = string.Join(", ", parameters.Select(member => member.Name));

        var unfilled = type
            .Members.Where(member => member.IsNeeded && !member.Role.IsParameter)
            .Select(member => member.Name)
            .ToList();

        // A member outside the constructor has no position: neither form of 'new' reaches it here.
        var remedy =
            unfilled.Count == 0
                ? ""
                : $"; 'select new' cannot fill {string.Join(", ", unfilled)} besides the constructor, so write criteria with a projection list, or [Sql]";

        refuse(
            construction.Range,
            $"'new {type.SimpleName}(...)' has {count} argument(s), but the constructor of '{type.SimpleName}' takes: {taken}{remedy}"
        );

        return null;
    }

    /// <summary>The settable members an initializer names.</summary>
    private List<(SelectedArgument Argument, ProjectedMember Member)>? Named()
    {
        var targets = new List<(SelectedArgument Argument, ProjectedMember Member)>();

        foreach (var argument in construction.Arguments)
        {
            var name = argument.Member!;

            var member = type.Members.FirstOrDefault(candidate =>
                candidate.Name == name.Text
                && (
                    candidate.Role.InitializedProperty is not null
                    || candidate.Role.AssignedProperty is not null
                )
            );

            if (member is null || targets.Any(target => target.Member == member))
            {
                refuse(name.Range, ReasonAgainst(name.Text, member is not null));

                return null;
            }

            targets.Add((argument, member));
        }

        var missing = type
            .Members.Where(member =>
                member.IsNeeded && targets.All(target => target.Member != member)
            )
            .Select(member => member.Name)
            .ToList();

        if (missing.Count == 0)
        {
            return targets;
        }

        refuse(
            construction.Range,
            $"'new {type.SimpleName} {{ ... }}' does not set {string.Join(", ", missing)}"
        );

        return null;
    }

    private string ReasonAgainst(string name, bool isRepeated)
    {
        if (isRepeated)
        {
            return $"'{name}' is set twice";
        }

        var isParameter = type.Members.Any(member =>
            member.Name == name && member.Role.IsParameter
        );

        return isParameter
            ? $"'{name}' of '{type.SimpleName}' is filled by the constructor; pass it by position in 'new {type.SimpleName}(...)'"
            : $"'{type.SimpleName}' has no property '{name}' that 'new {type.SimpleName} {{ ... }}' can set";
    }
}
