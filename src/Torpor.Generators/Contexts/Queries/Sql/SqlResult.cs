using Torpor.Generators.Projections;

namespace Torpor.Generators.Contexts.Queries.Sql;

/// <summary>What the return type of a <c>[Sql]</c> method decided: what the rows are read as, how many it takes, the type of a row as generated code names it, and the projection of a class.</summary>
internal sealed record SqlResult(
    SqlResultKind Kind,
    SqlCardinality Cardinality,
    string? Element,
    bool ElementIsValueType,
    ProjectedType? Projection
);
