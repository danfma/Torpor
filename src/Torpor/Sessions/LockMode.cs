namespace Torpor.Sessions;

/// <summary>
/// The pessimistic lock a call takes on the rows it reads (ADR-0020). NHibernate's name and its
/// <c>None</c>, <c>Upgrade</c>, <c>UpgradeNoWait</c> and <c>Force</c>; <see cref="UpgradeNoKey"/> is
/// Torpor's. NHibernate's <c>Read</c> and <c>Write</c> are not offered.
/// </summary>
/// <remarks>
/// <para>
/// A lock lasts until its transaction ends, so every locking call (a mode other than
/// <see cref="None"/>) needs a transaction of the session: one begun with
/// <see cref="ISession.BeginTransaction"/>, or the transaction the application supplied. Without one
/// the call throws <see cref="System.InvalidOperationException"/> before any I/O.
/// </para>
/// <para>
/// A lock verifies, it does not refresh: an entity the session already tracks keeps the state it
/// has. When it is versioned, its version is compared with the locked row's, and a difference is a
/// <see cref="StaleObjectStateException"/>; when it is not, nothing is compared, so only a versioned
/// entity is known to hold the state of the row it locked. <see cref="Force"/> makes the same
/// comparison in the statement that writes the version: the row must still have the version the
/// entity holds, or the call throws.
/// </para>
/// <para>
/// A lock that cannot be taken surfaces as the driver's exception, unchanged: on PostgreSQL a
/// <c>PostgresException</c> with <c>SqlState</c> <c>55P03</c>, for <see cref="UpgradeNoWait"/> and
/// for a <c>lock_timeout</c>, and <c>40P01</c> for a deadlock. Like any failed driver call inside a
/// transaction, it makes the session's transaction rollback-only, or discards a session over a
/// supplied transaction.
/// </para>
/// </remarks>
public enum LockMode
{
    /// <summary>No lock, the default: the call is exactly the call without a lock mode.</summary>
    None = 0,

    /// <summary>
    /// The exclusive row lock, waiting for it (<c>FOR UPDATE</c> on PostgreSQL): until the transaction
    /// ends no other transaction updates, deletes or locks the row. On PostgreSQL another
    /// transaction's insert of a row that references the locked one waits too.
    /// </summary>
    Upgrade = 1,

    /// <summary>
    /// <see cref="Upgrade"/>, failing at once instead of waiting when another transaction holds a
    /// conflicting lock (<c>FOR UPDATE NOWAIT</c> on PostgreSQL).
    /// </summary>
    UpgradeNoWait = 2,

    /// <summary>
    /// The lock of an update that changes no key, waiting for it (<c>FOR NO KEY UPDATE</c> on
    /// PostgreSQL): it excludes every other writer and locker of the row, <see cref="Upgrade"/> and
    /// <see cref="UpgradeNoKey"/> holders included. Meant for "read the root, decide, then update its
    /// columns" while other transactions insert rows that reference it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// That other transactions' inserts of referencing rows do not wait is PostgreSQL's behaviour
    /// under this lock, not a guarantee of the mode: a database without this strength takes its
    /// exclusive row lock, under which those inserts wait as under <see cref="Upgrade"/>.
    /// </para>
    /// <para>Unlike <see cref="Upgrade"/>, it does not guarantee two things:</para>
    /// <list type="bullet">
    /// <item>
    /// <description>
    /// <b>The rows that reference the locked row are not frozen.</b> Another transaction may insert
    /// one while the lock is held, so "read the children, decide, write" is protected only among
    /// transactions that all lock the root first.
    /// </description>
    /// </item>
    /// <item>
    /// <description>
    /// <b>A later delete of the locked entity, or an update of a key column, needs the stronger
    /// lock</b> and waits for every transaction that inserted a referencing row meanwhile; if that
    /// transaction then waits for this one, the database ends one of them as a deadlock. A key
    /// column is a column of the primary key or of a full unique constraint or unique index,
    /// whether a foreign key references it or not; a column that is only in a partial or an
    /// expression unique index is not one, and updates at once like any other column. A unit of
    /// work that may delete the root, or change such a column of it, locks it with
    /// <see cref="Upgrade"/>.
    /// </description>
    /// </item>
    /// </list>
    /// </remarks>
    UpgradeNoKey = 3,

    /// <summary>
    /// NHibernate's explicit increment: at once, a statement that writes only the version of a
    /// tracked, versioned entity. It takes the row's lock (on PostgreSQL the lock of an update that
    /// changes no key) and increments the version, so a session that loaded the old version fails
    /// its own write with a <see cref="StaleObjectStateException"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// It applies to <see cref="ISession.Lock"/> and to a <c>Get</c> of an entity the session
    /// already tracks, and to nothing else. It is refused, before any I/O, for an entity without a
    /// version (use <see cref="Upgrade"/> or <see cref="UpgradeNoKey"/>), for an entity whose
    /// identifier was altered in memory (as a flush refuses it), for a <c>Get</c> of an identifier
    /// the session does not track (load the entity first, with <see cref="Upgrade"/> if the row must
    /// be locked, then lock it with this mode) and for
    /// <see cref="Queries.Criteria.ICriteria{TEntity}.SetLockMode"/>.
    /// </para>
    /// <para>
    /// A stale row (one that changed or vanished since the entity was loaded) throws, and the
    /// version in memory stays as it was. On success the in-memory version is the one the row now
    /// holds, and nothing else about the entity moves: a column change still pending stays pending.
    /// </para>
    /// <para>
    /// With a counter version, a later flush of a column change in the same transaction is an
    /// ordinary checked update that increments again, as in NHibernate, and calling this twice
    /// increments twice. With a version the database generates (<c>xmin</c>), the version becomes the
    /// id of the writing transaction, and a second write of the same transaction (another call of
    /// this, or a flush) returns the same value, so the version does not change again.
    /// </para>
    /// <para>
    /// If the transaction rolls back, the version in memory is ahead of the row, as after any
    /// accepted flush whose transaction later fails: the unit of work restarts with a new session.
    /// </para>
    /// </remarks>
    Force = 4,
}
