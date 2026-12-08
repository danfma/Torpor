using System;

namespace Torpor.Sessions;

/// <summary>An entity or row does not belong to the session's fixed tenant.</summary>
public sealed class TenantMismatchException : InvalidOperationException
{
    /// <summary>Creates an ownership failure without disclosing another tenant.</summary>
    /// <param name="entityType">The entity type.</param>
    /// <param name="identifier">The identifier, when already known.</param>
    /// <param name="operation">The refused operation.</param>
    public TenantMismatchException(Type entityType, object? identifier, string operation)
        : base(
            $"Tenant ownership of '{entityType.FullName ?? entityType.Name}' with identifier '{identifier}' does not match the session during {operation}.{RemedyFor(operation)}"
        ) { }

    private static string RemedyFor(string operation) =>
        operation == TenantOperations.CollectionMembership
            ? " For a new untracked child with an empty tenant, call session.Add(child) before using a collection that does not cascade Persist; membership verification never assigns ownership."
            : string.Empty;
}
