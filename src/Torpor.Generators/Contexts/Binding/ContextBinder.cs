using System.Collections.Generic;
using System.Linq;

namespace Torpor.Generators.Contexts.Binding;

/// <summary>
/// Applies the rules of a context to what was read and selected (ADR-0023, Decisions 1 to 3): the
/// class can be a context, every aggregate is mapped and produces members of its own, and every
/// nested repository with queries is the repository of an aggregate. It reports nothing itself:
/// what the rules find is part of what it returns.
/// </summary>
internal static class ContextBinder
{
    public static ContextBinding Bind(ContextSelection selection)
    {
        var declaration = selection.Declaration;

        if (declaration.Problem is { } problem)
        {
            var refusal = ContextDiagnostic.Of(
                ContextDiagnostics.NotAContextClass,
                declaration.Class,
                declaration.Name,
                ReasonOf(problem)
            );

            return new ContextBinding(null, [refusal]);
        }

        var findings = new List<ContextDiagnostic>();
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
                repositories.Add(BindRepository(selection, aggregate, entity));
            }
        }

        findings.AddRange(RepositoriesWithoutAggregate(declaration));

        findings.AddRange(
            repositories
                .SelectMany(repository => repository.Queries)
                .SelectMany(query => query.Refusals)
        );

        return new ContextBinding(new BoundContext(declaration, repositories), findings);
    }

    /// <summary>TORP0076: a nested class named as a repository, with queries, whose entity the context does not list.</summary>
    private static IEnumerable<ContextDiagnostic> RepositoriesWithoutAggregate(
        ContextDeclaration declaration
    )
    {
        var repositories = new HashSet<string>(
            declaration.Aggregates.Select(aggregate => aggregate.RepositoryName)
        );

        var aggregates = string.Join(
            ", ",
            declaration.Aggregates.Select(aggregate => aggregate.EntityDisplay)
        );

        return declaration
            .Parts.Where(part => !repositories.Contains(part.Name))
            .Select(part =>
                ContextDiagnostic.Of(
                    ContextDiagnostics.RepositoryWithoutAggregate,
                    part.Class,
                    declaration.Name,
                    AggregateDeclaration.EntityNamedBy(part.Name),
                    aggregates
                )
            );
    }

    /// <summary>
    /// The repository of an accepted aggregate. A forwarder one of its queries declares again is
    /// left out, so the query's refusal is the only error of the build; the child of a collection
    /// that owns its key gets no <c>Add</c>.
    /// </summary>
    private static BoundRepository BindRepository(
        ContextSelection selection,
        SelectedAggregate aggregate,
        ContextEntity entity
    )
    {
        var declaration = aggregate.Declaration;

        var part = selection.Declaration.Parts.FirstOrDefault(candidate =>
            candidate.Name == declaration.RepositoryName
        );

        var methods = part?.Methods ?? default;
        var forwarders = RepositoryForwarders.Of(entity, aggregate.Owner is not { OwnsKey: true });
        var queries = new SignatureQueryBinder(selection, entity, forwarders);

        return new BoundRepository(
            declaration.RepositoryName,
            declaration.PropertyName,
            declaration.FieldName,
            entity,
            part?.Accessibility,
            [.. forwarders.Where(forwarder => !methods.Any(forwarder.IsRedeclaredBy))],
            [.. methods.Select(queries.Bind)]
        );
    }

    /// <summary>The rule a class breaks, as TORP0072 says it.</summary>
    private static string ReasonOf(ContextClassProblem problem) =>
        problem.Kind switch
        {
            ContextClassProblemKind.NotPartial => "it is not partial",
            ContextClassProblemKind.FileLocal => "it is a file-local type",
            ContextClassProblemKind.Static => "it is static",
            ContextClassProblemKind.Generic => "it is generic",
            ContextClassProblemKind.NestedInATypeThatIsNotPartial =>
                "it is nested in a type that is not partial",
            ContextClassProblemKind.AnotherBaseClass =>
                $"it has the base class '{problem.BaseClass}'",
            ContextClassProblemKind.PrimaryConstructor => "it declares a primary constructor",
            _ => "it declares a constructor taking ISession",
        };
}
