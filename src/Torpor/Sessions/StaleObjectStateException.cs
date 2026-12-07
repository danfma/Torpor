using System;

namespace Torpor.Sessions;

/// <summary>
/// A versioned <c>UPDATE</c> or <c>DELETE</c> affected no row (ADR-0010, Decision 3): another session
/// updated or deleted the row since this session loaded it, so the version it holds no longer matches.
/// Named as in NHibernate. The write was not applied; the session stays usable, its writes stay pending
/// and the entity stays stale, so the caller normally disposes the session and reloads.
/// </summary>
public sealed class StaleObjectStateException : InvalidOperationException
{
    /// <summary>Initializes the exception for a stale write.</summary>
    /// <param name="entityType">The type of the entity whose write found no row.</param>
    /// <param name="identifier">The identifier of the entity.</param>
    public StaleObjectStateException(Type entityType, object identifier)
        : base(
            $"The '{entityType.FullName ?? entityType.Name}' with identifier '{identifier}' was updated or deleted by another session, or no longer exists: its version no longer matches the row."
        )
    {
        EntityType = entityType;
        Identifier = identifier;
    }

    /// <summary>Gets the type of the entity whose write found no row.</summary>
    public Type EntityType { get; }

    /// <summary>Gets the identifier of the entity.</summary>
    public object Identifier { get; }
}
