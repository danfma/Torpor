namespace Torpor.Generators.Contexts.Queries.Language;

/// <summary>What a front end read of a query: <see cref="ReadQuery"/> or <see cref="RefusedQuery"/>.</summary>
internal abstract record QueryReading;

/// <summary>The query, read.</summary>
internal sealed record ReadQuery(QueryModel Model) : QueryReading;

/// <summary>The finding that stopped the reading.</summary>
internal sealed record RefusedQuery(QueryFinding Finding) : QueryReading;
