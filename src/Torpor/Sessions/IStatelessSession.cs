using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.MultiTenancy;

namespace Torpor.Sessions;

/// <summary>
/// A session without a unit of work (ADR-0033), for bulk work: no identity map, no snapshot, no
/// dirty check, no cascade. <see cref="Insert{TEntity}(TEntity)"/>,
/// <see cref="Update{TEntity}(TEntity)"/> and <see cref="Delete{TEntity}(TEntity)"/> each send their
/// statement before they return, and nothing is pending afterwards.
/// </summary>
/// <remarks>
/// <para>
/// It is not an <see cref="ISession"/> and shares no base with it: the same words mean different
/// things here. Not thread-safe; a call while a statement of the session is executing (from a value
/// converter) throws <see cref="InvalidOperationException"/>.
/// </para>
/// <para>
/// Without a transaction of its own every write commits on its own. A write the server rejected,
/// and a write that found no row, leave the session <see cref="SessionState.Open"/> with the
/// instance as it was (an unset tenant, filled before the statement, stays filled); a write whose
/// outcome is unknown (a lost connection, a timeout after the statement was sent, or a provider that
/// reports no row count) leaves it <see cref="SessionState.Faulted"/>: the job must dispose it and
/// re-read what it needs. Inside a transaction begun by <see cref="BeginTransaction"/> a failed write
/// makes the transaction rollback-only, and a rollback leaves the session open; instances written
/// inside a transaction that rolls back keep what the session did to them (an advanced version, a
/// stored generated version, a filled tenant), so a job that retries re-reads them first. Over a
/// supplied transaction (ADR-0018) a failed write faults the session and the application rolls back.
/// </para>
/// <para>
/// The async writes follow <see cref="ISession"/>'s rule: whatever is checked when the entity or the
/// collection is admitted throws from the call itself, because admission runs before the task is
/// returned. That is a null entity or collection, an unmapped type, a refusal of the write for its
/// type, a tenant that is not the session's, a call while a statement executes, a disposed or faulted
/// session and, for the multiple calls, a null element, a count that is negative or that the
/// enumeration does not match, and an exception thrown by the collection's <c>Count</c> or its
/// enumerator. Every failure after admission (the connection, the statements, the converters that
/// bind them, the server's answer, accepting what it stored) faults the returned task. A cancelled
/// token, once the session, the argument and the type were checked, returns a cancelled task and
/// admits, sends and fills nothing.
/// </para>
/// <para>
/// A call works on the entities it was given, not on copies of them: they must not be changed until
/// the call returns, or its task completes. A change made meanwhile (a converter, another thread) may
/// be written. The tenant is the exception: it is verified immediately before each entity is bound, and
/// an entity that has no tenant or another one at that moment, or that holds a reference to a parent of
/// another tenant, is refused with <see cref="TenantMismatchException"/>, so a foreign value present
/// then is never sent. A change made while that same entity is being bound (by a converter of one of its
/// own columns) is not covered, as in the flush of an <see cref="ISession"/>. In the async forms this
/// refusal faults the task, unlike the refusal at admission, which throws from the call.
/// </para>
/// <para>
/// <see cref="InsertMultiple{TEntity}(IReadOnlyCollection{TEntity})"/>,
/// <see cref="UpdateMultiple{TEntity}(IReadOnlyCollection{TEntity})"/> and
/// <see cref="DeleteMultiple{TEntity}(IReadOnlyCollection{TEntity})"/> send the rows of one type at
/// once, and count as one write for everything above. Outside a transaction a call that writes more
/// than one row is all or nothing: an insert goes in one batch the provider applies atomically, or in
/// a transaction of the call's own; an update or a delete always runs in a transaction of the call's
/// own, because a row that affects nothing must undo the others. The call commits that transaction, or
/// rolls it back, before it returns; a rollback that succeeded leaves the outcome known and the
/// session open, and a commit or rollback that failed leaves it <see cref="SessionState.Faulted"/>.
/// </para>
/// <para>
/// A multiple call is one batch, built in memory: its statements, its parameters and a copy of the
/// references of its collection all exist at once, and nothing is sent in chunks. For a very large
/// import, split the collection into calls of a size the process and the server take, inside a
/// transaction so that the whole import is still all or nothing.
/// </para>
/// <para>
/// The collection is checked whole before anything is sent: a null element, or an entity of another
/// tenant, anywhere in it refuses the call, with nothing sent and the tenant of no element filled;
/// each call lists what its entity type refuses. An empty collection does nothing and opens no
/// connection. The same instance twice is not detected: the database refuses the second insert on its
/// key, and finds no row for the second delete, or the second update of a versioned entity; the call is
/// undone.
/// </para>
/// <para>
/// The references of the collection are copied once, through its enumerator, when the call begins,
/// and the call verifies, binds and accepts only that copy: elements added, removed or replaced
/// afterwards have no effect on it, whether the change comes from another thread or from a
/// converter. The entities themselves are not copied (see above). A collection whose enumeration
/// gives another number of elements than its <c>Count</c> reports, or that reports a negative count,
/// is refused with <see cref="InvalidOperationException"/> before anything is sent. An exception its
/// enumerator throws is thrown by the call itself, in the async forms too. The copy costs one
/// reference per row, in memory rented from a pool and given back when the call ends.
/// </para>
/// <para>
/// Collections are ignored: a write neither inserts nor deletes their members. References are
/// written as the foreign key they hold and never cascaded, so a job writes parents before children.
/// </para>
/// </remarks>
public interface IStatelessSession : IDisposable, IAsyncDisposable
{
    /// <summary>Gets the lifecycle of the session; reading it never throws.</summary>
    SessionState State { get; }

    /// <summary>Gets the tenant the session is bound to, or <see langword="null"/> when it has none.</summary>
    TenantIdentifier? TenantIdentifier { get; }

    /// <summary>
    /// Inserts a row now. Every mapped column is bound, the generated version excluded; a generated
    /// version the statement returns is stored on the entity once it succeeded. A tenant that is
    /// unset is filled with the session's; one that is another's, or a loaded reference target whose
    /// tenant is another or still unset, throws before any SQL and leaves the entity as it was. A filled
    /// tenant stays filled if the write fails afterwards.
    /// </summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="entity">The entity; its identifier is assigned by the application.</param>
    /// <exception cref="ArgumentNullException"><paramref name="entity"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The entity type is not mapped, the entity is the child of a key-owning collection (its owner's
    /// key is not part of it), a statement of the session is executing, or the session must be
    /// discarded.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The write was applied, but a version converter rejected the version the statement returned or
    /// the entity could not accept what it stored: the exception wraps the cause (the converter's own
    /// exception when a transaction is active and the failure came from the returned version). Outside
    /// a transaction the write is committed and the session must be discarded; inside one, roll the
    /// transaction back and read the entity again.
    /// </exception>
    /// <exception cref="TenantMismatchException">The tenant of the entity is not the session's.</exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    void Insert<TEntity>(TEntity entity)
        where TEntity : class;

    /// <summary>Inserts a row now, asynchronously; see <see cref="Insert{TEntity}(TEntity)"/>.</summary>
    /// <remarks>
    /// What admission refuses throws from the call, every later failure faults the task: see
    /// <see cref="IStatelessSession"/>.
    /// </remarks>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="entity">The entity.</param>
    /// <param name="cancellationToken">Cancels the statement.</param>
    /// <returns>A task that completes when the row is written.</returns>
    ValueTask InsertAsync<TEntity>(TEntity entity, CancellationToken cancellationToken = default)
        where TEntity : class;

    /// <summary>
    /// Updates a row now, setting every updatable column (the columns but the key, the version and the
    /// tenant), because there is no snapshot to say which changed. The update is checked against the
    /// version the entity carries, and a counter version moves to the value the row now holds once the
    /// statement succeeded.
    /// </summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="entity">The entity.</param>
    /// <exception cref="ArgumentNullException"><paramref name="entity"/> is null.</exception>
    /// <exception cref="StaleObjectStateException">
    /// The statement affected no row: the row changed or was deleted since the entity was read, it
    /// belongs to another tenant, or it never existed. The entity is left as it was, but for an unset
    /// tenant that was filled before the statement.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The entity type is not mapped, is mapped <c>Mutable(false)</c>, has no column an update can set,
    /// a statement of the session is executing, or the session must be discarded.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The write was applied, but a version converter rejected the version the statement returned or
    /// the entity could not accept what it stored: the exception wraps the cause (the converter's own
    /// exception when a transaction is active and the failure came from the returned version). Outside
    /// a transaction the write is committed and the session must be discarded; inside one, roll the
    /// transaction back and read the entity again.
    /// </exception>
    /// <exception cref="TenantMismatchException">The tenant of the entity is not the session's.</exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    void Update<TEntity>(TEntity entity)
        where TEntity : class;

    /// <summary>Updates a row now, asynchronously; see <see cref="Update{TEntity}(TEntity)"/>.</summary>
    /// <remarks>
    /// What admission refuses throws from the call, every later failure faults the task: see
    /// <see cref="IStatelessSession"/>.
    /// </remarks>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="entity">The entity.</param>
    /// <param name="cancellationToken">Cancels the statement.</param>
    /// <returns>A task that completes when the row is written.</returns>
    ValueTask UpdateAsync<TEntity>(TEntity entity, CancellationToken cancellationToken = default)
        where TEntity : class;

    /// <summary>
    /// Deletes a row now by its identifier and, for a versioned entity, its version. No row is read
    /// first and nothing cascades: children are neither loaded nor deleted.
    /// </summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="entity">The entity.</param>
    /// <exception cref="ArgumentNullException"><paramref name="entity"/> is null.</exception>
    /// <exception cref="StaleObjectStateException">The statement affected no row.</exception>
    /// <exception cref="InvalidOperationException">
    /// The entity type is not mapped, a statement of the session is executing, or the session must be
    /// discarded.
    /// </exception>
    /// <exception cref="TenantMismatchException">The tenant of the entity is not the session's.</exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    void Delete<TEntity>(TEntity entity)
        where TEntity : class;

    /// <summary>Deletes a row now, asynchronously; see <see cref="Delete{TEntity}(TEntity)"/>.</summary>
    /// <remarks>
    /// What admission refuses throws from the call, every later failure faults the task: see
    /// <see cref="IStatelessSession"/>.
    /// </remarks>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="entity">The entity.</param>
    /// <param name="cancellationToken">Cancels the statement.</param>
    /// <returns>A task that completes when the row is deleted.</returns>
    ValueTask DeleteAsync<TEntity>(TEntity entity, CancellationToken cancellationToken = default)
        where TEntity : class;

    /// <summary>
    /// Inserts many rows of one type now, in the collection's order, as the statements of
    /// <see cref="Insert{TEntity}(TEntity)"/>. Outside a transaction the whole call is all or nothing;
    /// inside one, its statements join it. Versions the statements return are stored on the entities
    /// only once the whole call succeeded. A mixed import calls it once per type, parents first.
    /// </summary>
    /// <remarks>
    /// An entity that is the child of a key-owning collection, anywhere in the collection, refuses the
    /// call, since its owner's key is not part of it. See <see cref="IStatelessSession"/> for the
    /// collection and for what a call costs.
    /// </remarks>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="entities">The entities; none may be null.</param>
    /// <exception cref="ArgumentNullException"><paramref name="entities"/> is null.</exception>
    /// <exception cref="ArgumentException">An element is null; the message names its position.</exception>
    /// <exception cref="InvalidOperationException">
    /// The entity type is not mapped or is the child of a key-owning collection, a statement of the
    /// session is executing, the collection enumerates another number of elements than it reports, or
    /// the session must be discarded.
    /// </exception>
    /// <exception cref="TenantMismatchException">The tenant of an entity is not the session's.</exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    void InsertMultiple<TEntity>(IReadOnlyCollection<TEntity> entities)
        where TEntity : class;

    /// <summary>Inserts many rows now, asynchronously; see <see cref="InsertMultiple{TEntity}(IReadOnlyCollection{TEntity})"/>.</summary>
    /// <remarks>
    /// What admission refuses throws from the call, every later failure faults the task: see
    /// <see cref="IStatelessSession"/>.
    /// </remarks>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="entities">The entities.</param>
    /// <param name="cancellationToken">Cancels the statements.</param>
    /// <returns>A task that completes when the rows are written.</returns>
    ValueTask InsertMultipleAsync<TEntity>(
        IReadOnlyCollection<TEntity> entities,
        CancellationToken cancellationToken = default
    )
        where TEntity : class;

    /// <summary>
    /// Updates many rows of one type now, in the collection's order, as the statements of
    /// <see cref="Update{TEntity}(TEntity)"/>: every updatable column, checked against the version each
    /// entity carries. Outside a transaction the statements run in a transaction of the call's own, so a
    /// row that affects nothing undoes the others; the call then throws
    /// <see cref="StaleObjectStateException"/> and no entity is changed. Counter versions advance, and
    /// generated ones are stored, only once the whole call succeeded.
    /// </summary>
    /// <remarks>
    /// An entity mapped <c>Mutable(false)</c>, or with no column an update can set, refuses the call. See
    /// <see cref="IStatelessSession"/> for the collection and for what a call costs.
    /// </remarks>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="entities">The entities; none may be null.</param>
    /// <exception cref="ArgumentNullException"><paramref name="entities"/> is null.</exception>
    /// <exception cref="ArgumentException">An element is null; the message names its position.</exception>
    /// <exception cref="StaleObjectStateException">A statement affected no row.</exception>
    /// <exception cref="InvalidOperationException">
    /// The entity type is not mapped, is mapped <c>Mutable(false)</c>, has no column an update can set,
    /// a statement of the session is executing, the collection enumerates another number of elements
    /// than it reports, or the session must be discarded.
    /// </exception>
    /// <exception cref="TenantMismatchException">The tenant of an entity is not the session's.</exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    void UpdateMultiple<TEntity>(IReadOnlyCollection<TEntity> entities)
        where TEntity : class;

    /// <summary>Updates many rows now, asynchronously; see <see cref="UpdateMultiple{TEntity}(IReadOnlyCollection{TEntity})"/>.</summary>
    /// <remarks>
    /// What admission refuses throws from the call, every later failure faults the task: see
    /// <see cref="IStatelessSession"/>.
    /// </remarks>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="entities">The entities.</param>
    /// <param name="cancellationToken">Cancels the statements.</param>
    /// <returns>A task that completes when the rows are written.</returns>
    ValueTask UpdateMultipleAsync<TEntity>(
        IReadOnlyCollection<TEntity> entities,
        CancellationToken cancellationToken = default
    )
        where TEntity : class;

    /// <summary>
    /// Deletes many rows of one type now, by identifier and version, in the collection's order, as
    /// <see cref="Delete{TEntity}(TEntity)"/>; nothing cascades. Outside a transaction the statements
    /// run in a transaction of the call's own, so a row that affects nothing undoes the others.
    /// </summary>
    /// <remarks>
    /// No mapped type refuses a delete. See <see cref="IStatelessSession"/> for the collection and for
    /// what a call costs.
    /// </remarks>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="entities">The entities; none may be null.</param>
    /// <exception cref="ArgumentNullException"><paramref name="entities"/> is null.</exception>
    /// <exception cref="ArgumentException">An element is null; the message names its position.</exception>
    /// <exception cref="StaleObjectStateException">A statement affected no row.</exception>
    /// <exception cref="InvalidOperationException">
    /// The entity type is not mapped, a statement of the session is executing, the collection
    /// enumerates another number of elements than it reports, or the session must be discarded.
    /// </exception>
    /// <exception cref="TenantMismatchException">The tenant of an entity is not the session's.</exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    void DeleteMultiple<TEntity>(IReadOnlyCollection<TEntity> entities)
        where TEntity : class;

    /// <summary>Deletes many rows now, asynchronously; see <see cref="DeleteMultiple{TEntity}(IReadOnlyCollection{TEntity})"/>.</summary>
    /// <remarks>
    /// What admission refuses throws from the call, every later failure faults the task: see
    /// <see cref="IStatelessSession"/>.
    /// </remarks>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="entities">The entities.</param>
    /// <param name="cancellationToken">Cancels the statements.</param>
    /// <returns>A task that completes when the rows are deleted.</returns>
    ValueTask DeleteMultipleAsync<TEntity>(
        IReadOnlyCollection<TEntity> entities,
        CancellationToken cancellationToken = default
    )
        where TEntity : class;

    /// <summary>
    /// Begins a transaction that every statement of the session joins until it completes. Committing
    /// flushes nothing, because nothing is pending.
    /// </summary>
    /// <returns>The transaction; disposing it without a commit rolls it back, and the session stays open.</returns>
    /// <exception cref="InvalidOperationException">
    /// A transaction of this session is still active, the session runs in a transaction the
    /// application supplied, the session must be discarded, or the session's connection opened and
    /// is no longer open.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    ISessionTransaction BeginTransaction();

    /// <summary>Begins a transaction asynchronously; see <see cref="BeginTransaction"/>.</summary>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The transaction; disposing it without a commit rolls it back.</returns>
    /// <exception cref="InvalidOperationException">
    /// A transaction of this session is still active, the session runs in a transaction the
    /// application supplied, the session must be discarded, or the session's connection opened and
    /// is no longer open.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    ValueTask<ISessionTransaction> BeginTransactionAsync(
        CancellationToken cancellationToken = default
    );
}
