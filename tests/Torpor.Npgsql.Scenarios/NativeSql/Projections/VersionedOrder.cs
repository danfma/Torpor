using System;

namespace Torpor.Npgsql.Scenarios.NativeSql.Projections;

/// <summary>
/// A DTO with a row version: a <c>uint?</c> member, a provider type since ADR-0030, filled from
/// <c>xmin</c> or left null by a NULL.
/// </summary>
public sealed record VersionedOrder(Guid Id, uint? RowVersion);
