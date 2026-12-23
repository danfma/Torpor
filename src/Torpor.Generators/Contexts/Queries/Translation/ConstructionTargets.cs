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
    private readonly ConstructionAdvice _advice = new(construction, type);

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

        refuse(
            construction.Range,
            parameters.Count == 0
                ? _advice.TakesNoArgument()
                : $"'new {type.SimpleName}(...)' has {count} argument(s), but the constructor of '{type.SimpleName}' takes: {_advice.Taken(parameters)}"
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
                refuse(name.Range, _advice.ReasonAgainst(name.Text, member is not null));

                return null;
            }

            targets.Add((argument, member));
        }

        var missing = type
            .Members.Where(member =>
                member.IsNeeded && targets.All(target => target.Member != member)
            )
            .ToList();

        if (missing.Count == 0)
        {
            return targets;
        }

        // What only the constructor takes, no initializer sets: say so before that form is tried.
        var remedy = missing.Any(member =>
            member.Role.IsParameter && member.Role.InitializedProperty is null
        )
            ? "; "
                + (
                    _advice.OutsideTheConstructor()
                    ?? $"pass what the constructor takes by position in 'new {type.SimpleName}(...)'"
                )
            : "";

        var names = string.Join(", ", missing.Select(member => member.Name));

        refuse(
            construction.Range,
            $"'new {type.SimpleName} {{ ... }}' does not set {names}{remedy}"
        );

        return null;
    }
}
