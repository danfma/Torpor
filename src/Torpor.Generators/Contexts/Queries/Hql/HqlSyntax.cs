using System.Collections.Generic;

namespace Torpor.Generators.Contexts.Queries.Hql;

/// <summary>A parsed query of the subset: <c>from Entity alias [where …] [order by …]</c>.</summary>
internal sealed record HqlQuery(
    HqlToken Entity,
    string? Alias,
    HqlExpression? Where,
    List<HqlOrdering> OrderBy
);

/// <summary>A property path, <c>o.Status</c> or <c>o.Total.Amount</c>, with its text span.</summary>
internal sealed record HqlPath(List<string> Segments, int Position, int Length);

internal sealed record HqlOrdering(HqlPath Path, bool Descending);

internal abstract record HqlExpression;

internal sealed record HqlAnd(HqlExpression Left, HqlExpression Right) : HqlExpression;

internal sealed record HqlOr(HqlExpression Left, HqlExpression Right) : HqlExpression;

internal sealed record HqlNot(HqlExpression Operand) : HqlExpression;

internal sealed record HqlComparison(HqlPath Path, string Operator, HqlToken Parameter)
    : HqlExpression;

internal sealed record HqlNullTest(HqlPath Path, bool Negated) : HqlExpression;
