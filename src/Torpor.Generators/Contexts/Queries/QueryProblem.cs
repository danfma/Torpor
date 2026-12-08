using System;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Contexts.Queries;

/// <summary>
/// A problem a query translator found, at a position inside the query text (-1 when it concerns
/// the whole query), or at <see cref="At"/> when that is set, before it is located in the source.
/// </summary>
internal sealed record QueryProblem(
    DiagnosticDescriptor Descriptor,
    int Position,
    int Length,
    string[] Arguments,
    Torpor.Generators.Pipeline.SourceSpan? At = null
);

/// <summary>Thrown by a translator to stop at the first problem it cannot continue past.</summary>
internal sealed class QueryProblemException(QueryProblem problem) : Exception(problem.Descriptor.Id)
{
    public QueryProblem Problem { get; } = problem;
}
