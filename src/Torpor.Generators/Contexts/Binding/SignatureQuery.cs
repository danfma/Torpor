using System.Collections.Generic;

namespace Torpor.Generators.Contexts.Binding;

/// <summary>
/// A query derived from a method's signature (ADR-0023, Decision 5): one equality filter per value
/// parameter, joined by AND, the result its return type asks for and the token it passes on.
/// </summary>
internal sealed record SignatureQuery(
    ReturnShape Shape,
    IReadOnlyList<EqualityFilter> Filters,
    string? CancellationToken
) : QueryPlan;
