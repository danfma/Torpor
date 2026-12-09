using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Contexts.Queries;
using Torpor.Generators.Emission;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Binding;

/// <summary>
/// Applies the rules of a context to what was read and selected (ADR-0023, Decisions 1 to 3): the
/// class can be a context, every aggregate is mapped and produces members of its own, and every
/// nested repository with queries is the repository of an aggregate. It reports nothing itself:
/// what the rules find is part of what it returns.
/// </summary>
internal static class ContextBinder
{
    public static ContextBinding Bind(ContextSelection selection, QueryKinds kinds)
    {
        var declaration = selection.Declaration;

        if (declaration.Problem is { } problem)
        {
            var refusal = PipelineDiagnostic.Of(
                ContextDiagnostics.NotAContextClass,
                declaration.Class,
                declaration.Name,
                ContextClassReasons.Of(problem)
            );

            return new ContextBinding(null, [refusal]);
        }

        var findings = new List<PipelineDiagnostic>();
        var accepted = new List<AggregateDeclaration>();
        var repositories = new List<BoundRepository>();
        var refusedParts = new List<RefusedRepository>();

        foreach (var aggregate in selection.Aggregates)
        {
            var surface = new RepositorySurface(
                aggregate.Part,
                aggregate.Entity is { } mapped
                    ? RepositoryForwarders.Of(mapped, aggregate.Ownership)
                    : []
            );

            if (AggregateRules.RefusalOf(declaration, aggregate, accepted, surface) is { } refused)
            {
                findings.Add(refused);

                continue;
            }

            if (RepositoryRules.UnsupportedShape(declaration, aggregate) is { } shapeRefusal)
            {
                findings.Add(shapeRefusal);

                // Refusing implementations does not free the aggregate's entity or member names.
                accepted.Add(aggregate.Declaration);

                if (BindRefusedRepository(aggregate.Part) is { } part)
                {
                    refusedParts.Add(part);
                }

                continue;
            }

            if (RepositoryRules.TooVisible(declaration, aggregate) is { } visibilityRefusal)
            {
                findings.Add(visibilityRefusal);

                continue;
            }

            accepted.Add(aggregate.Declaration);

            if (AggregateRules.OwnershipWarningOf(declaration, aggregate) is { } warning)
            {
                findings.Add(warning);
            }

            // An aggregate whose mapping was rejected has no entity: that mapping's own diagnostic
            // already fails the build.
            if (aggregate.Entity is { } entity)
            {
                repositories.Add(BindRepository(selection, aggregate, entity, surface, kinds));
            }
        }

        findings.AddRange(RepositoryRules.WithoutAggregate(declaration));
        findings.AddRange(RepositoryRules.SetAside(declaration));

        findings.AddRange(
            repositories.SelectMany(repository =>
                RepositoryRules.UnusableReplacements(declaration, repository)
            )
        );

        findings.AddRange(
            repositories
                .SelectMany(repository => repository.Queries)
                .SelectMany(query => query.Refusals)
        );

        return new ContextBinding(
            new BoundContext(declaration, repositories, refusedParts),
            findings
        );
    }

    /// <summary>Only a shape-refused part that can take implementations gets a bound refusal.</summary>
    private static RefusedRepository? BindRefusedRepository(RepositoryPart? part) =>
        part is { CanTakeImplementations: true, ShapeProblem: { } reason, Methods.Count: > 0 }
            ? new RefusedRepository(
                part.Name,
                $"partial {(part.IsRecord ? "record" : "class")} {GeneratedSyntax.Identifier(part.Name)}",
                part.Methods,
                $"{ContextDiagnostics.NotARepositoryClass.Id}: {reason}."
            )
            : null;

    /// <summary>
    /// The repository of an accepted aggregate. A forwarder one of its queries declares again is
    /// left out, and so is the <c>Session</c> property when a query took its name, so the query's
    /// refusal is the only error of the build; the child of a collection that owns its key gets
    /// no <c>Add</c>.
    /// </summary>
    private static BoundRepository BindRepository(
        ContextSelection selection,
        SelectedAggregate aggregate,
        ContextEntity entity,
        RepositorySurface surface,
        QueryKinds kinds
    )
    {
        var declaration = aggregate.Declaration;

        var part = aggregate.Part;

        var methods = part?.Methods ?? default;
        var forwarders = surface.Offered.ToArray();

        return new BoundRepository(
            declaration,
            entity,
            surface,
            [
                .. methods.Select(method =>
                    kinds.Of(method.Kind).Bind(method, selection, entity, forwarders)
                ),
            ]
        );
    }
}
