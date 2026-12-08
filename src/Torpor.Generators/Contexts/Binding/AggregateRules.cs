using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;

namespace Torpor.Generators.Contexts.Binding;

/// <summary>
/// What refuses an aggregate a repository (ADR-0023, Decisions 2 and 3), in order; the first rule
/// that finds something speaks. An aggregate is checked against those accepted before it, so the
/// second of two that clash is the one refused.
/// </summary>
internal static class AggregateRules
{
    private static readonly Func<
        ContextDeclaration,
        SelectedAggregate,
        IReadOnlyList<AggregateDeclaration>,
        ContextDiagnostic?
    >[] Rules =
    [
        static (context, aggregate, _) => Unmapped(context, aggregate),
        static (context, aggregate, _) => UnusableProperty(context, aggregate.Declaration),
        static (context, aggregate, _) => UnusableRepository(context, aggregate.Declaration),
        static (context, aggregate, accepted) =>
            SharedMember(context, aggregate.Declaration, accepted),
        static (context, aggregate, accepted) =>
            SameEntity(context, aggregate.Declaration, accepted),
    ];

    private static readonly Func<
        string,
        ContextDeclaration,
        AggregateDeclaration,
        string,
        string?
    >[] NameRules =
    [
        static (name, _, _, _) =>
            SyntaxFacts.IsValidIdentifier(name) ? null : "it is not a C# identifier",
        static (name, context, _, _) =>
            name == context.Name ? "it is the name of the context" : null,
        static (name, _, _, _) =>
            ContextNames.ContextMembers.Contains(name)
                ? $"a session context already has a member named '{name}'"
                : null,
        static (_, _, aggregate, sibling) =>
            aggregate.PropertyName == aggregate.RepositoryName
                ? $"it is also the name of the {sibling} of this aggregate"
                : null,
    ];

    /// <summary>Why the aggregate gets no repository, or <see langword="null"/> when it gets one.</summary>
    public static ContextDiagnostic? RefusalOf(
        ContextDeclaration context,
        SelectedAggregate aggregate,
        IReadOnlyList<AggregateDeclaration> accepted
    ) =>
        Rules
            .Select(rule => rule(context, aggregate, accepted))
            .FirstOrDefault(refusal => refusal is not null);

    /// <summary>TORP0075: the aggregate is accepted, and is a child of a collection that owns its children.</summary>
    public static ContextDiagnostic? OwnershipWarningOf(
        ContextDeclaration context,
        SelectedAggregate aggregate
    ) =>
        aggregate is { Owner: { } owner, Collection: { } collection }
            ? ContextDiagnostic.Of(
                ContextDiagnostics.ChildListedAsAggregate,
                aggregate.Declaration.Attribute,
                aggregate.Declaration.EntityDisplay,
                context.Name,
                owner,
                collection
            )
            : null;

    /// <summary>TORP0073: the entity has no mapping in the compilation.</summary>
    private static ContextDiagnostic? Unmapped(
        ContextDeclaration context,
        SelectedAggregate aggregate
    ) =>
        aggregate.IsMapped
            ? null
            : ContextDiagnostic.Of(
                ContextDiagnostics.UnmappedAggregate,
                aggregate.Declaration.Attribute,
                aggregate.Declaration.EntityDisplay,
                context.Name
            );

    /// <summary>TORP0096 for <c>Property = "…"</c>.</summary>
    private static ContextDiagnostic? UnusableProperty(
        ContextDeclaration context,
        AggregateDeclaration aggregate
    ) =>
        aggregate.Property is { } name
        && ProblemOf(name, context, aggregate, "repository class") is { } problem
            ? ContextDiagnostic.Of(
                ContextDiagnostics.UnusableAggregateName,
                aggregate.Attribute,
                ContextNames.PropertyArgument,
                name,
                aggregate.EntityDisplay,
                context.Name,
                "repository property",
                problem,
                aggregate.DefaultPropertyName
            )
            : null;

    /// <summary>TORP0096 for <c>Repository = "…"</c>.</summary>
    private static ContextDiagnostic? UnusableRepository(
        ContextDeclaration context,
        AggregateDeclaration aggregate
    ) =>
        aggregate.Repository is { } name
        && ProblemOf(name, context, aggregate, "repository property") is { } problem
            ? ContextDiagnostic.Of(
                ContextDiagnostics.UnusableAggregateName,
                aggregate.Attribute,
                ContextNames.RepositoryArgument,
                name,
                aggregate.EntityDisplay,
                context.Name,
                "repository class",
                problem,
                aggregate.DefaultRepositoryName
            )
            : null;

    /// <summary>
    /// Why a name the user chose cannot be a member of the context, the first rule it breaks.
    /// <paramref name="sibling"/> is how the message names the aggregate's other member, which
    /// the name must differ from. A keyword is not a problem: generated code writes it escaped.
    /// </summary>
    private static string? ProblemOf(
        string name,
        ContextDeclaration context,
        AggregateDeclaration aggregate,
        string sibling
    ) =>
        NameRules
            .Select(rule => rule(name, context, aggregate, sibling))
            .FirstOrDefault(problem => problem is not null);

    /// <summary>TORP0074: an aggregate accepted before produces a member of the same name.</summary>
    private static ContextDiagnostic? SharedMember(
        ContextDeclaration context,
        AggregateDeclaration aggregate,
        IReadOnlyList<AggregateDeclaration> accepted
    ) =>
        accepted
            .SelectMany(other =>
                MembersOf(aggregate)
                    .Intersect(MembersOf(other))
                    .Select(member =>
                        Clash(context, other, aggregate, $"both produce the member '{member}'")
                    )
            )
            .FirstOrDefault();

    /// <summary>TORP0074: the entity is already listed, under other names.</summary>
    private static ContextDiagnostic? SameEntity(
        ContextDeclaration context,
        AggregateDeclaration aggregate,
        IReadOnlyList<AggregateDeclaration> accepted
    ) =>
        accepted
            .Where(other => other.EntityIdentity == aggregate.EntityIdentity)
            .Select(other => Clash(context, other, aggregate, "are the same entity"))
            .FirstOrDefault();

    /// <summary>The members an aggregate adds to its context: the property, the repository class, and the field behind the property.</summary>
    private static string[] MembersOf(AggregateDeclaration aggregate) =>
        [aggregate.PropertyName, aggregate.RepositoryName, aggregate.FieldName];

    private static ContextDiagnostic Clash(
        ContextDeclaration context,
        AggregateDeclaration first,
        AggregateDeclaration second,
        string reason
    ) =>
        ContextDiagnostic.Of(
            ContextDiagnostics.DuplicateAggregateMember,
            second.Attribute,
            first.EntityDisplay,
            second.EntityDisplay,
            context.Name,
            reason
        );
}
