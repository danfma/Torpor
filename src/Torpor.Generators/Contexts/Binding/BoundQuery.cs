using System;
using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Contexts.Queries;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Binding;

/// <summary>
/// A query method and what it becomes. A method with <see cref="Refusals"/> has no
/// <see cref="Plan"/> and is implemented with a body that throws.
/// </summary>
internal sealed record BoundQuery
{
    private BoundQuery(
        QueryMethod method,
        QueryPlan? plan,
        IReadOnlyList<PipelineDiagnostic> refusals
    )
    {
        Method = method;
        Plan = plan;
        Refusals = refusals;
    }

    public QueryMethod Method { get; }

    public QueryPlan? Plan { get; }

    public IReadOnlyList<PipelineDiagnostic> Refusals { get; }

    public static BoundQuery Planned(QueryMethod method, QueryPlan plan) =>
        new(method, plan ?? throw new ArgumentNullException(nameof(plan)), []);

    public static BoundQuery Refused(QueryMethod method, IReadOnlyList<PipelineDiagnostic> refusals)
    {
        if (refusals.Count == 0)
        {
            throw new ArgumentException("A refused query needs a refusal.", nameof(refusals));
        }

        return new BoundQuery(method, null, Array.AsReadOnly(refusals.ToArray()));
    }
}
