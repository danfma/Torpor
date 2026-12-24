using System;

namespace Torpor.Benchmarks.Queries.ColumnMaps;

/// <summary>The five-member projection of the column map cache measurement.</summary>
public sealed record ItemSummary(
    Guid Id,
    string Name,
    int Quantity,
    decimal UnitPrice,
    DateTime CreatedAt
);
