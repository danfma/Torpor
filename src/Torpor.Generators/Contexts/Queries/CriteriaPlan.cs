using System.Collections.Generic;

namespace Torpor.Generators.Contexts.Queries;

/// <summary>
/// A query that runs as a criteria query (ADR-0011): the entity, the C# of its restriction and
/// orderings over the generated <c>&lt;Stem&gt;Columns</c>, and the method parameters it binds.
/// Signature queries and the HQL subset both translate to it, so neither needs a new runtime path.
/// </summary>
internal sealed record CriteriaPlan(
    ContextEntity Entity,
    string? Where,
    List<string> Orderings,
    HashSet<string> UsedParameters
);
