using System;

namespace Torpor.Testing.Publishing.Classes;

/// <summary>The tenant-first composite key of a seat (ADR-0026).</summary>
public readonly record struct SeatKey(Guid TenantId, Guid Id);
