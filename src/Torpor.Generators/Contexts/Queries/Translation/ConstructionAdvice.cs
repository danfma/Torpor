using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Contexts.Queries.Language;
using Torpor.Generators.Projections;

namespace Torpor.Generators.Contexts.Queries.Translation;

/// <summary>What to say of a <c>new</c> whose arguments do not match the class it creates.</summary>
/// <param name="construction">The <c>new</c> as written.</param>
/// <param name="type">The class it creates.</param>
internal sealed class ConstructionAdvice(ConstructionSelection construction, ProjectedType type)
{
    /// <summary>The names of the constructor's parameters, with what they cannot fill.</summary>
    public string Taken(IReadOnlyList<ProjectedMember> parameters)
    {
        var names = string.Join(", ", parameters.Select(member => member.Name));

        return OutsideTheConstructor() is { } unfilled ? $"{names}; {unfilled}" : names;
    }

    /// <summary>
    /// Why a constructor without parameters takes nothing, and the initializer to write when the
    /// class has a member to set.
    /// </summary>
    public string TakesNoArgument()
    {
        var constructor = $"the constructor of '{type.SimpleName}' takes no argument";

        return type.Members.Count == 0
            ? $"{constructor}, and it has no member a column can fill"
            : $"{constructor}, so write {Initializer()}";
    }

    /// <summary>
    /// What to say of a member outside the constructor that is needed, or that the initializer
    /// names, or null without one: it has no position, and the forms are not mixed. The initializer
    /// fills the class when it can set each parameter in use; otherwise neither form does.
    /// </summary>
    public string? OutsideTheConstructor()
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

    /// <summary>Why the initializer cannot set the name it was written with.</summary>
    public string ReasonAgainst(string name, bool isRepeated)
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

    /// <summary>
    /// The initializer to write instead, with the members in use, or else every member.
    /// </summary>
    private string Initializer()
    {
        var used = type.Members.Where(IsInUse).ToList();

        var members = used.Count > 0 ? used : type.Members.ToList();
        var assignments = string.Join(", ", members.Select(member => $"{member.Name} = ..."));

        return $"'new {type.SimpleName} {{ {assignments} }}'";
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
}
