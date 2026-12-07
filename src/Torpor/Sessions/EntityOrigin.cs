namespace Torpor.Sessions;

/// <summary>
/// How an entity reached the session, which decides how a collection is wired
/// (<c>IEntityPersistence.AttachLoaders</c>, ADR-0009, Decision 2).
/// </summary>
public enum EntityOrigin
{
    /// <summary>Hydrated from a row: its collections are uninitialized and load on first read.</summary>
    Loaded,

    /// <summary><c>Add</c>ed by the user: its collections wrap what the domain already holds and never load.</summary>
    Added,

    /// <summary>An instance the session never saw, being deleted: its collections are uninitialized, so the delete cascade loads the children the database holds, and the members the domain's list holds are queued.</summary>
    Unseen,
}
