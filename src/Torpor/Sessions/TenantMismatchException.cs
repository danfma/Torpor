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
            $"Tenant ownership of '{entityType.FullName ?? entityType.Name}'{Identified(identifier)} does not match the session during {operation}.{RemedyFor(operation)}"
        ) { }

    private static string Identified(object? identifier) =>
        identifier is null ? string.Empty : $" with identifier '{identifier}'";

    /// <summary>
    /// The way out, only where one exists and only for the path that raised the failure: adding the
    /// child helps a collection that does not cascade Persist and a queue that is about to load,
    /// and cannot help when the owner is being deleted or the member is already tracked.
    /// </summary>
    private static string RemedyFor(string operation) =>
        operation switch
        {
            TenantOperations.CollectionMembership =>
                " For a new untracked child with an empty tenant, call session.Add(child) before using a collection that does not cascade Persist; membership verification never assigns ownership.",
            TenantOperations.QueuedMembership =>
                " For a new untracked child with an empty tenant, call session.Add(child), or flush when the collection cascades Persist, before loading the collection; membership verification never assigns ownership.",
            TenantOperations.RemovedOwnerMembership =>
                " The owner is being deleted, so adding the child cannot help: take the child out of the collection before deleting the owner; membership verification never assigns ownership.",
            _ => string.Empty,
        };
}
