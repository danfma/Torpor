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
    /// <summary>
    /// The names of the constructor's parameters, with the way out: what to write for a member
    /// outside the constructor, or else to drop the arguments past the last parameter.
    /// </summary>
    public string Taken(IReadOnlyList<ProjectedMember> parameters)
    {
        var names = string.Join(", ", parameters.Select(member => member.Name));
        var isPastTheLast = construction.Arguments.Count > parameters.Count;
        var remedy = OutsideTheConstructor() ?? (isPastTheLast ? "pass only those" : null);

        return remedy is null ? names : $"{names}; {remedy}";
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
    /// The needed members an initializer leaves unset. What only the constructor takes, no
    /// initializer sets, so the way out is said before that form is tried.
    /// </summary>
    public string NotSet(IReadOnlyList<ProjectedMember> missing)
    {
        var isConstructorOnly = missing.Any(member =>
            member.Role.IsParameter && member.Role.InitializedProperty is null
        );

        var remedy = isConstructorOnly
            ? "; "
                + (
                    OutsideTheConstructor()
                    ?? $"pass what the constructor takes by position in 'new {type.SimpleName}(...)'"
                )
            : "";

        var names = string.Join(", ", missing.Select(member => member.Name));

        return $"'new {type.SimpleName} {{ ... }}' does not set {names}{remedy}";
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
    /// The initializer to write instead, for a class with a member, which both callers make sure
    /// of. It names the members in use; every member when none is, or when the <c>new</c> passes
    /// more values by position than those. It says so when the values outnumber the members too.
    /// </summary>
    private string Initializer()
    {
        var used = type.Members.Where(IsInUse).ToList();
        var holdsEveryValue = construction.IsNamed || used.Count >= construction.Arguments.Count;

        var members = used.Count > 0 && holdsEveryValue ? used : type.Members.ToList();
        var assignments = string.Join(", ", members.Select(member => $"{member.Name} = ..."));

        var initializer = $"'new {type.SimpleName} {{ {assignments} }}'";

        return construction.IsNamed || construction.Arguments.Count <= members.Count
            ? initializer
            : $"{initializer}, leaving out the values no member takes";
    }

    /// <summary>
    /// Whether the member is needed, or the construction as written gives it a value: by its name,
    /// or by its position among the parameters. A value past the last parameter may be meant for
    /// any member outside the constructor, so each of those is in use then.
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

        var parameterCount = type.Members.Count(other => other.Role.IsParameter);

        if (!member.Role.IsParameter)
        {
            return parameterCount > 0 && construction.Arguments.Count > parameterCount;
        }

        // Parameters come first in the members, in their own order.
        return type.Members.TakeWhile(other => other != member).Count()
            < construction.Arguments.Count;
    }
}
