using System;

namespace Torpor.Sessions;

/// <summary>
/// An <c>UPDATE</c> or <c>DELETE</c> affected no row (ADR-0010/0013, generalized by ADR-0019 to every
/// update and delete): the row is missing, hidden from the session (row-level security), or its
/// tenant or version no longer matches. No foreign-tenant existence probe runs.
/// Named as in NHibernate, whose session is also unusable after it. The write was not applied and no
/// in-memory version changed, but the write stays pending and the entity stays stale. Under
/// <see cref="FlushMode.Auto"/> every later flush and native statement flushes first and throws again;
/// under <see cref="FlushMode.Commit"/> a stream is refused while writes are pending and the commit
/// flush throws again; <c>Get</c> of the entity returns the stale instance. An explicit transaction is
/// rollback-only. The session is not discarded for the caller (ADR-0010, Decision 4): dispose it
/// and redo the work in a new session, which loads the row at its current version.
/// </summary>
/// <remarks>
/// A change of a collection's membership can raise it for the collection's owner, not only for the
/// entity that changed: a loaded, versioned owner is guarded by a version-only <c>UPDATE</c> sent
/// before every other write of the flush (ADR-0024), so a stale owner is found before any child is
/// sent. Two transactions that add children of the same root conflict here instead of deadlocking.
/// </remarks>
public sealed class StaleObjectStateException : InvalidOperationException
{
    /// <summary>Initializes the exception for a stale write.</summary>
    /// <param name="entityType">The type of the entity whose write found no row.</param>
    /// <param name="identifier">The identifier of the entity.</param>
    public StaleObjectStateException(Type entityType, object identifier)
        : base(
            $"The '{entityType.FullName ?? entityType.Name}' with identifier '{identifier}' was updated or deleted by another session, no longer exists, or is not visible to this session (row-level security): the write affected no row."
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
