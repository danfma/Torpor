using System.Collections.Generic;
using Torpor.Generators.Emission;
using Torpor.Generators.Projections;

namespace Torpor.Generators.Contexts.Queries.Sql;

/// <summary>
/// A query written as native SQL (ADR-0023, Decision 6): the interpolated string it becomes, what
/// its rows are read as and how many it takes, the token it passes on, the refresh of tracked rows,
/// whether its entities are read read-only (ADR-0032, Decision 1) and, for a class, the projection
/// that reads a row into it.
/// </summary>
internal sealed record SqlQuery(
    IReadOnlyList<SqlPiece> Pieces,
    SqlResultKind Result,
    SqlCardinality Cardinality,
    string? Element,
    bool ElementIsValueType,
    string? CancellationToken,
    SqlRefresh Refresh,
    bool ReadOnly,
    ProjectedType? Projection
) : QueryPlan
{
    public override void Write(
        CodeWriter code,
        QueryMethod method,
        QueryTarget target,
        string name,
        string modifiers
    ) => SqlQueryEmitter.Write(code, method, this, target, name, modifiers);

    /// <summary>The class the rows are projected into; the file that holds the query writes the projection.</summary>
    public override IEnumerable<ProjectedType> Projections => Projection is { } type ? [type] : [];
}
