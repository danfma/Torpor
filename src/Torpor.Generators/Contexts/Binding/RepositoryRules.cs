using System.Collections.Generic;
using System.Linq;

namespace Torpor.Generators.Contexts.Binding;

/// <summary>
/// What the rules of a context say of the repository parts the user declared (ADR-0023, Decisions
/// 3 and 4): a part that is the repository of no aggregate (TORP0076), a part more visible than
/// the entity its members expose (TORP0098), and a method left aside for an attribute (TORP0097).
/// </summary>
internal static class RepositoryRules
{
    /// <summary>The accessibilities that let another assembly name a nested class.</summary>
    private static readonly IReadOnlyCollection<string> VisibleOutside =
    [
        "public",
        "protected",
        "protected internal",
    ];

    /// <summary>
    /// TORP0076: a nested class named as a repository, with queries, that is the repository of no
    /// aggregate. When the entity it is named after is listed, its repository has another name,
    /// and the message says which.
    /// </summary>
    public static IEnumerable<ContextDiagnostic> WithoutAggregate(ContextDeclaration context)
    {
        var repositories = new HashSet<string>(
            context.Aggregates.Select(aggregate => aggregate.RepositoryName)
        );

        return context
            .Parts.Where(part => !repositories.Contains(part.Name))
            .Select(part =>
                ContextDiagnostic.Of(
                    ContextDiagnostics.RepositoryWithoutAggregate,
                    part.Class,
                    context.Name,
                    part.Name,
                    WayOutOf(context, AggregateDeclaration.EntityNamedBy(part.Name))
                )
            );
    }

    /// <summary>
    /// TORP0098: the user's part of an aggregate's repository can be named from another assembly,
    /// and the entity or its identifier, which every forwarder exposes, cannot.
    /// </summary>
    public static ContextDiagnostic? TooVisible(
        ContextDeclaration context,
        SelectedAggregate aggregate
    )
    {
        var part = context.Parts.FirstOrDefault(candidate =>
            candidate.Name == aggregate.Declaration.RepositoryName
        );

        var isExposed =
            part is not null
            && context.IsVisibleOutsideItsAssembly
            && VisibleOutside.Contains(part.Accessibility);

        return isExposed && part is not null && aggregate.Entity is { IsPublic: false } entity
            ? ContextDiagnostic.Of(
                ContextDiagnostics.RepositoryTooVisible,
                part.Class,
                context.Name,
                part.Name,
                part.Accessibility,
                entity.IsEntityPublic
                    ? $"the identifier '{entity.IdType.Replace("global::", "")}' of '{entity.Name}'"
                    : $"the entity '{entity.Name}'"
            )
            : null;
    }

    /// <summary>TORP0097, as information: each method of the context's repository parts left aside for an attribute.</summary>
    public static IEnumerable<ContextDiagnostic> SetAside(ContextDeclaration context) =>
        context
            .Parts.SelectMany(part => part.SetAside)
            .Select(method =>
                ContextDiagnostic.Of(
                    ContextDiagnostics.MethodSetAside,
                    method.Anchor,
                    method.Name,
                    method.Attribute
                )
            );

    /// <summary>What TORP0076 says of the entity a repository class is named after: where its repository is, or that it is not listed.</summary>
    private static string WayOutOf(ContextDeclaration context, string entity)
    {
        var listed = context.Aggregates.FirstOrDefault(aggregate => aggregate.EntityName == entity);

        if (listed is not null)
        {
            return $"the repository of '{entity}' in '{context.Name}' is named '{listed.RepositoryName}'; declare the methods in '{listed.RepositoryName}'";
        }

        var aggregates = string.Join(
            ", ",
            context.Aggregates.Select(aggregate => aggregate.EntityDisplay)
        );

        return $"'{entity}' is not an aggregate of '{context.Name}'; the aggregates are: {aggregates}; add [Aggregate(typeof({entity}))]";
    }
}
