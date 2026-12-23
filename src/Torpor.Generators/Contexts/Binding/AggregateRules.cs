using System;
using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Pipeline;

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
        RepositorySurface,
        PipelineDiagnostic?
    >[] Rules =
    [
        static (context, aggregate, _, _) => Unmapped(context, aggregate),
        static (context, aggregate, _, surface) =>
            new NameCheck(context, aggregate, surface, IsProperty: true).Refusal(),
        static (context, aggregate, _, surface) =>
            new NameCheck(context, aggregate, surface, IsProperty: false).Refusal(),
        static (context, aggregate, accepted, _) =>
            SharedMember(context, aggregate.Declaration, accepted),
        static (context, aggregate, accepted, _) =>
            SameEntity(context, aggregate.Declaration, accepted),
    ];

    /// <summary>Why an aggregate cannot reserve its entity and member names, or <see langword="null"/>.</summary>
    public static PipelineDiagnostic? RefusalOf(
        ContextDeclaration context,
        SelectedAggregate aggregate,
        IReadOnlyList<AggregateDeclaration> accepted,
        RepositorySurface surface
    ) =>
        Rules
            .Select(rule => rule(context, aggregate, accepted, surface))
            .FirstOrDefault(refusal => refusal is not null);

    /// <summary>TORP0075: the aggregate is accepted, and is a child of a collection that owns its children.</summary>
    public static PipelineDiagnostic? OwnershipWarningOf(
        ContextDeclaration context,
        SelectedAggregate aggregate
    ) =>
        aggregate.Owner is { } owner
            ? PipelineDiagnostic.Of(
                ContextDiagnostics.ChildListedAsAggregate,
                aggregate.Declaration.Attribute,
                aggregate.Declaration.EntityDisplay,
                context.Name,
                owner.OwnerEntity,
                owner.Collection
            )
            : null;

    /// <summary>
    /// TORP0073: the entity has no mapping in the compilation, or is a subtype no row can be of,
    /// which has no repository to give.
    /// </summary>
    private static PipelineDiagnostic? Unmapped(
        ContextDeclaration context,
        SelectedAggregate aggregate
    ) =>
        aggregate is { IsMapped: true, HasNoRows: false }
            ? null
            : PipelineDiagnostic.Of(
                ContextDiagnostics.UnmappedAggregate,
                aggregate.Declaration.Attribute,
                aggregate.Declaration.EntityDisplay,
                context.Name,
                aggregate.HasNoRows
                    ? "is an abstract subclass with no concrete type below it (TORP0168); map a concrete type below it, or remove the [Aggregate]"
                    : "has no ClassMapping in this assembly; the context must live in the assembly of its mappings"
            );

    /// <summary>TORP0074: an aggregate accepted before produces a member of the same name.</summary>
    private static PipelineDiagnostic? SharedMember(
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
    private static PipelineDiagnostic? SameEntity(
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

    private static PipelineDiagnostic Clash(
        ContextDeclaration context,
        AggregateDeclaration first,
        AggregateDeclaration second,
        string reason
    ) =>
        PipelineDiagnostic.Of(
            ContextDiagnostics.DuplicateAggregateMember,
            second.Attribute,
            first.EntityDisplay,
            second.EntityDisplay,
            context.Name,
            reason
        );
}
