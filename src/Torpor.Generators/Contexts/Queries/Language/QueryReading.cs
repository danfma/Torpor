namespace Torpor.Generators.Contexts.Queries.Language;

/// <summary>
/// What a front end read of a query: <see cref="ReadQuery"/> or <see cref="RefusedQuery"/>. A front
/// end may have a reading of its own for what it cannot yet say, which it turns into one of the two
/// before the binder sees it.
/// </summary>
internal abstract record QueryReading;

/// <summary>The query, read.</summary>
internal sealed record ReadQuery(QueryModel Model) : QueryReading;

/// <summary>The finding that stopped the reading.</summary>
internal sealed record RefusedQuery(QueryFinding Finding) : QueryReading;
