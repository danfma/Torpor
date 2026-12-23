using System.Collections.Generic;
using Torpor.Generators.Emission;

namespace Torpor.Generators.Contexts.Queries.Signatures;

/// <summary>
/// A query derived from a method's signature (ADR-0023, Decision 5): one equality filter per value
/// parameter, joined by AND, the associations it fetches and the result its return type asks for.
/// </summary>
internal sealed record SignatureQuery(
    ReturnShape Shape,
    IReadOnlyList<EqualityFilter> Filters,
    IReadOnlyList<string> Fetches,
    string? Page
) : QueryPlan
{
    public override void Write(
        CodeWriter code,
        QueryMethod method,
        QueryTarget target,
        string name,
        string modifiers
    ) => SignatureQueryEmitter.Write(code, method, this, target, name, modifiers);
}
