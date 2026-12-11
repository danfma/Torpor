using System;

namespace Torpor.Testing.Publishing.Classes;

/// <summary>The tenant-first composite key of a class group (ADR-0026): the tenant and a client-assigned id.</summary>
public readonly record struct ClassGroupKey(Guid TenantId, Guid Id);
