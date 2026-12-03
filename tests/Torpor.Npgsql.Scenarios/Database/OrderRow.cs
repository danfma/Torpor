using System;

namespace Torpor.Npgsql.Scenarios.Database;

/// <summary>An <c>orders</c> row as PostgreSQL holds it, read without Torpor.</summary>
public sealed record OrderRow(
    Guid Id,
    string Number,
    string Status,
    string? Notes,
    DateTimeOffset? PlacedAt,
    int Version,
    decimal TotalAmount,
    string TotalCurrency
);
