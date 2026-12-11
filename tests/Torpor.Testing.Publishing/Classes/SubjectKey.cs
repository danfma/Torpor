using System;

namespace Torpor.Testing.Publishing.Classes;

/// <summary>A tenant-first composite key with a natural text leaf (ADR-0026).</summary>
public readonly record struct SubjectKey(Guid TenantId, string Code);
