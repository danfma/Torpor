namespace Torpor.Sessions;

/// <summary>
/// What a row of a native entity query does to an entity the session already tracks (ADR-0023,
/// Amendment 2; ADR-0009, Decision 3). A row of an entity the session does not track is hydrated
/// and tracked as loaded, whatever the value.
/// </summary>
/// <remarks>
/// <para>
/// The refresh applies to a tracked entity that is loaded or marked for deletion. An entity that
/// is new, or being inserted, updated or deleted by a flush, is never refreshed: its row is not the
/// state it stands for. A collection of the entity is not part of a row and is not refreshed, and
/// a reference whose key the row holds forgets the target it had loaded. The row's tenant is
/// verified first, as for any native row.
/// </para>
/// <para>
/// <b>When it applies.</b> A refresh is applied as each row is read, not when the call ends, unlike
/// the new entities of a call, which are published only once it succeeds. A later row that fails
/// (a missing column, a null key, a row of another tenant, a second entity for a unique result)
/// leaves the refreshes already applied in place. That is a deliberate limit: a row the database
/// returned is a true state of its entity, and deferring a refresh would mean keeping every row's
/// values until the call ends. What a full refresh discarded does not come back.
/// </para>
/// <para>
/// A native entity query needs every mapped column in its result, the version's included, so no
/// mode asks for more than the query already returns.
/// </para>
/// </remarks>
public enum EntityRefresh
{
    /// <summary>
    /// The tracked instance is returned as it is, in-memory state and all. An <c>UPDATE ... RETURNING</c>
    /// of a tracked entity hands back its in-memory state, not the row it just wrote.
    /// </summary>
    None = 0,

    /// <summary>
    /// Only the instance's version takes the row's. A change pending in memory stays pending, and
    /// the flush checks it against the new version, so a native write of another member does not
    /// make the flush fail. It does not protect a member both sides changed: a pending change of
    /// the same member is flushed over the native write, which only <see cref="Full"/> keeps. The
    /// entity must have a version column.
    /// </summary>
    Version = 1,

    /// <summary>
    /// NHibernate's <c>Refresh</c>: the instance's members and its snapshot come from the row, and
    /// the changes pending in memory are discarded.
    /// </summary>
    Full = 2,
}
