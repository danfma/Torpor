using System.Collections.Generic;
using Torpor.Generators.Contexts.Binding;
using Torpor.Generators.Emission;

namespace Torpor.Generators.Contexts.Queries.Signatures;

/// <summary>
/// A query derived from a method's signature (ADR-0023, Decision 5): one equality filter per value
/// parameter, joined by AND, the result its return type asks for and the token it passes on.
/// </summary>
internal sealed record SignatureQuery(
    ReturnShape Shape,
    IReadOnlyList<EqualityFilter> Filters,
    string? CancellationToken
) : QueryPlan
{
    public override void Write(
        CodeWriter code,
        QueryMethod method,
        BoundRepository repository,
        string name,
        string modifiers
    ) => SignatureQueryEmitter.Write(code, method, this, repository, name, modifiers);
}
