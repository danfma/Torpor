using System;

namespace Torpor.Testing.Publishing.Classes;

/// <summary>The tenant-first composite key of a staff link (ADR-0026).</summary>
public readonly record struct StaffLinkKey(Guid TenantId, Guid Id);
