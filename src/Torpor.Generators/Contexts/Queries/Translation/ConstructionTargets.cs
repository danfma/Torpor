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

        refuse(
            construction.Range,
            parameters.Count == 0
                ? TakesNoArgument()
                : $"'new {type.SimpleName}(...)' has {count} argument(s), but the constructor of '{type.SimpleName}' takes: {Taken(parameters)}"
        );

        return null;
    }

    private string Taken(List<ProjectedMember> parameters)
    {
        var names = string.Join(", ", parameters.Select(member => member.Name));

        return OutsideTheConstructor() is { } unfilled ? $"{names}; {unfilled}" : names;
    }

    /// <summary>The initializer to write instead, with what it must set, or else what it may.</summary>
    private string TakesNoArgument()
    {
        var needed = type.Members.Where(member => member.IsNeeded).ToList();
        var members = needed.Count > 0 ? needed : type.Members.ToList();
        var assignments = string.Join(", ", members.Select(member => $"{member.Name} = ..."));

        return $"the constructor of '{type.SimpleName}' takes no argument, so write 'new {type.SimpleName} {{ {assignments} }}'";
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
            .ToList();

        if (missing.Count == 0)
        {
            return targets;
        }

        // What the constructor takes, no initializer sets: say so before the other form is tried.
        var remedy = missing.Any(member => member.Role.IsParameter)
            ? "; "
                + (
                    OutsideTheConstructor()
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

    /// <summary>
    /// Why neither form of <c>new</c> creates the class as asked, or null when one may: a member
    /// outside the constructor that is needed, or that the initializer names, has no position,
    /// and the forms are not mixed.
    /// </summary>
    private string? OutsideTheConstructor()
    {
        var unfilled = type
            .Members.Where(member =>
                !member.Role.IsParameter && (member.IsNeeded || IsInitialized(member.Name))
            )
            .Select(member => member.Name)
            .ToList();

        return unfilled.Count == 0 || type.Members.All(member => !member.Role.IsParameter)
            ? null
            : $"'select new' cannot fill {string.Join(", ", unfilled)} besides the constructor, so write criteria with a projection list, or [Sql]";
    }

    /// <summary>Whether an initializer sets the member.</summary>
    private bool IsInitialized(string name) =>
        construction.Arguments.Any(argument => argument.Member?.Text == name);

    private string ReasonAgainst(string name, bool isRepeated)
    {
        if (isRepeated)
        {
            return $"'{name}' is set twice";
        }

        var isParameter = type.Members.Any(member =>
            member.Name == name && member.Role.IsParameter
        );

        if (!isParameter)
        {
            return $"'{type.SimpleName}' has no property '{name}' that 'new {type.SimpleName} {{ ... }}' can set";
        }

        var remedy = OutsideTheConstructor()
            ?? $"pass it by position in 'new {type.SimpleName}(...)'";

        return $"'{name}' of '{type.SimpleName}' is filled by the constructor; {remedy}";
    }
}
