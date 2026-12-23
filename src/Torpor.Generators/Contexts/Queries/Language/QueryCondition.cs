using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Queries.Language;

/// <summary>A condition of a <c>where</c> clause.</summary>
/// <param name="Range">Where the condition is written.</param>
internal abstract record QueryCondition(TextRange Range);

/// <summary>Terms joined by <c>&amp;&amp;</c>, or by <c>||</c> when <see cref="IsOr"/>.</summary>
internal sealed record JunctionCondition(
    bool IsOr,
    EquatableArray<QueryCondition> Terms,
    TextRange Range
) : QueryCondition(Range);

/// <summary>A condition under <c>!</c>.</summary>
internal sealed record NegationCondition(QueryCondition Term, TextRange Range)
    : QueryCondition(Range);

/// <summary>Two operands and the operator between them.</summary>
internal sealed record ComparisonCondition(
    QueryOperand Left,
    ComparisonOperator Operator,
    QueryOperand Right,
    TextRange Range
) : QueryCondition(Range);

/// <summary><c>values.Contains(o.Member)</c>.</summary>
internal sealed record MembershipCondition(NameOperand Values, MemberOperand Item, TextRange Range)
    : QueryCondition(Range);

/// <summary>A call that is a condition by itself.</summary>
internal sealed record FunctionCondition(CallOperand Call, TextRange Range) : QueryCondition(Range);

internal enum ComparisonOperator
{
    Equal,
    NotEqual,
    Less,
    LessOrEqual,
    Greater,
    GreaterOrEqual,
}
