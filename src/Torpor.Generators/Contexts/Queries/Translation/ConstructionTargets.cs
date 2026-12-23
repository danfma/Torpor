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

    /// <summary>
    /// Why a constructor without parameters takes nothing, and the initializer to write when the
    /// class has a member to set.
    /// </summary>
    private string TakesNoArgument()
    {
        var constructor = $"the constructor of '{type.SimpleName}' takes no argument";

        return type.Members.Count == 0
            ? $"{constructor}, and it has no member a column can fill"
            : $"{constructor}, so write {Initializer()}";
    }

    /// <summary>
    /// The initializer to write instead, with the members in use that it can set, or else every
    /// member.
    /// </summary>
    private string Initializer()
    {
        var used = type
            .Members.Where(member =>
                IsInUse(member)
                && (
                    member.Role.InitializedProperty is not null
                    || member.Role.AssignedProperty is not null
                )
            )
            .ToList();

        var members = used.Count > 0 ? used : type.Members.ToList();
        var assignments = string.Join(", ", members.Select(member => $"{member.Name} = ..."));

        return $"'new {type.SimpleName} {{ {assignments} }}'";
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

        // What only the constructor takes, no initializer sets: say so before that form is tried.
        var remedy = missing.Any(member =>
            member.Role.IsParameter && member.Role.InitializedProperty is null
        )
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
    /// What to say of a member outside the constructor that is needed, or that the initializer
    /// names, or null without one: it has no position, and the forms are not mixed. The initializer
    /// fills the class when it can set each parameter in use; otherwise neither form does.
    /// </summary>
    private string? OutsideTheConstructor()
    {
        var unfilled = type
            .Members.Where(member => !member.Role.IsParameter && IsInUse(member))
            .Select(member => member.Name)
            .ToList();

        var parameters = type.Members.Where(member => member.Role.IsParameter).ToList();

        if (unfilled.Count == 0 || parameters.Count == 0)
        {
            return null;
        }

        var isInitializable = parameters
            .Where(IsInUse)
            .All(member => member.Role.InitializedProperty is not null);

        return isInitializable
            ? $"write {Initializer()}"
            : $"'select new' cannot fill {string.Join(", ", unfilled)} besides the constructor, so write criteria with a projection list, or [Sql]";
    }

    /// <summary>
    /// Whether the member is needed, or the construction as written gives it a value: by its name,
    /// or by its position among the parameters.
    /// </summary>
    private bool IsInUse(ProjectedMember member)
    {
        if (member.IsNeeded)
        {
            return true;
        }

        if (construction.IsNamed)
        {
            return construction.Arguments.Any(argument => argument.Member!.Text == member.Name);
        }

        // Parameters come first in the members, in their own order.
        return member.Role.IsParameter
            && type.Members.TakeWhile(other => other != member).Count()
                < construction.Arguments.Count;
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

        if (!isParameter)
        {
            return $"'{type.SimpleName}' has no property '{name}' that 'new {type.SimpleName} {{ ... }}' can set";
        }

        var remedy = OutsideTheConstructor()
            ?? $"pass it by position in 'new {type.SimpleName}(...)'";

        return $"'{name}' of '{type.SimpleName}' is filled by the constructor; {remedy}";
    }
}
