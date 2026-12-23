using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Queries.Language;

/// <summary>
/// A query as written, with nothing of the form that wrote it (ADR-0038, Decision 3): compared by
/// value, so the pipeline can cache it, and read by one binder whatever the front end.
/// </summary>
/// <param name="Variable">The range variable.</param>
/// <param name="Source">What the variable ranges over, as written.</param>
/// <param name="Filters">The condition of each <c>where</c> clause, in order.</param>
/// <param name="Orderings">The keys of the <c>orderby</c> clause, in order.</param>
/// <param name="Selection">What <c>select</c> takes; null for the range variable.</param>
internal sealed record QueryModel(
    QueryName Variable,
    QueryName Source,
    EquatableArray<QueryCondition> Filters,
    EquatableArray<QueryOrdering> Orderings,
    QuerySelection? Selection
);

/// <summary>A run of the query's text, which its positions are counted in.</summary>
internal sealed record TextRange(int Start, int Length);

/// <summary>A name written in the query.</summary>
internal sealed record QueryName(string Text, TextRange Range);

/// <summary>A key of <c>orderby</c>.</summary>
internal sealed record QueryOrdering(MemberOperand Member, bool Descending);
