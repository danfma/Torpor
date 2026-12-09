using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Contexts.Queries;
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
    public static ContextBinding Bind(ContextSelection selection, QueryKinds? kinds = null)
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

        foreach (var aggregate in selection.Aggregates)
        {
            if (AggregateRules.RefusalOf(declaration, aggregate, accepted) is { } refused)
            {
                findings.Add(refused);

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
                repositories.Add(
                    BindRepository(selection, aggregate, entity, kinds ?? QueryKinds.Default)
                );
            }
        }

        findings.AddRange(RepositoryRules.WithoutAggregate(declaration));
        findings.AddRange(RepositoryRules.SetAside(declaration));

        findings.AddRange(
            repositories.SelectMany(repository =>
                RepositoryRules.LessAccessibleReplacements(declaration, repository)
            )
        );

        findings.AddRange(
            repositories
                .SelectMany(repository => repository.Queries)
                .SelectMany(query => query.Refusals)
        );

        return new ContextBinding(new BoundContext(declaration, repositories), findings);
    }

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
        QueryKinds kinds
    )
    {
        var declaration = aggregate.Declaration;

        var part = aggregate.Part;

        var methods = part?.Methods ?? default;
        var forwarders = RepositoryForwarders.Of(entity, aggregate.Ownership);

        return new BoundRepository(
            declaration,
            entity,
            new RepositorySurface(part, EquatableArray.From(forwarders)),
            [
                .. methods.Select(method =>
                    kinds.Of(method.Kind).Bind(method, selection, entity, forwarders)
                ),
            ]
        );
    }
}
