using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Queries.Language;

/// <summary>What a <c>select</c> takes other than the range variable (ADR-0041, Decision 6).</summary>
/// <param name="Range">Where the selected expression is written.</param>
internal abstract record QuerySelection(TextRange Range);

/// <summary><c>select o.Member</c>.</summary>
internal sealed record ValueSelection(MemberOperand Member, TextRange Range)
    : QuerySelection(Range);

/// <summary>
/// <c>select new T(...)</c>, or <c>select new T { Member = path }</c> when <see cref="IsNamed"/>.
/// </summary>
/// <param name="Type">The type as written, without type arguments.</param>
/// <param name="Arguments">The selected members, in the order written.</param>
/// <param name="IsNamed">Whether each argument names the member it fills.</param>
/// <param name="Range">Where the expression is written.</param>
internal sealed record ConstructionSelection(
    QueryName Type,
    EquatableArray<SelectedArgument> Arguments,
    bool IsNamed,
    TextRange Range
) : QuerySelection(Range);

/// <summary>A member of the entity that a <c>new</c> takes.</summary>
/// <param name="Value">The path read.</param>
/// <param name="Member">The member it fills, for the initializer form.</param>
internal sealed record SelectedArgument(MemberOperand Value, QueryName? Member);
