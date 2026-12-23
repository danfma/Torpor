using System;
using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Queries;

/// <summary>
/// A query method and what it becomes. A refused one has no <see cref="Plan"/> and is implemented
/// with a body that throws; its <see cref="Refusals"/> say why, and are empty where a declaration
/// of the context already does. A planned one may still have
/// <see cref="Warnings"/>, which are reported and do not stop it.
/// </summary>
internal sealed record BoundQuery
{
    private BoundQuery(
        QueryMethod method,
        QueryPlan? plan,
        IReadOnlyList<PipelineDiagnostic> refusals,
        IReadOnlyList<PipelineDiagnostic> warnings
    )
    {
        Method = method;
        Plan = plan;
        Refusals = refusals;
        Warnings = warnings;
    }

    public QueryMethod Method { get; }

    public QueryPlan? Plan { get; }

    public IReadOnlyList<PipelineDiagnostic> Refusals { get; }

    public IReadOnlyList<PipelineDiagnostic> Warnings { get; }

    public static BoundQuery Planned(QueryMethod method, QueryPlan plan) =>
        Planned(method, plan, []);

    public static BoundQuery Planned(
        QueryMethod method,
        QueryPlan plan,
        IReadOnlyList<PipelineDiagnostic> warnings
    ) =>
        new(
            method,
            plan ?? throw new ArgumentNullException(nameof(plan)),
            [],
            Array.AsReadOnly(warnings.ToArray())
        );

    public static BoundQuery Refused(QueryMethod method, IReadOnlyList<PipelineDiagnostic> refusals)
    {
        if (refusals.Count == 0)
        {
            throw new ArgumentException("A refused query needs a refusal.", nameof(refusals));
        }

        return new BoundQuery(method, null, Array.AsReadOnly(refusals.ToArray()), []);
    }

    /// <summary>A query refused only for what a declaration of its context reports.</summary>
    public static BoundQuery RefusedByTheContext(QueryMethod method) => new(method, null, [], []);
}
