using System;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Queries.Criteria;

namespace Torpor.Sessions;

/// <summary>
/// A session without a unit of work (ADR-0033), for bulk work: no identity map, no snapshot, no
/// dirty check, no cascade. Writes (<see cref="Insert{TEntity}(TEntity)"/>,
/// <see cref="Update{TEntity}(TEntity)"/>, <see cref="Delete{TEntity}(TEntity)"/>) execute their
/// statement before returning, and reads (<see cref="Get{TEntity, TId}(TId)"/>,
/// <see cref="Refresh{TEntity}(TEntity)"/>, <see cref="Query{TEntity}"/>,
/// <see cref="CreateSQLQuery"/>) hydrate fresh untracked instances on every call without flushing.
/// </summary>
/// <remarks>
/// <para>
/// It is not an <see cref="ISession"/> and shares no base with it: the same words mean different
/// things here. Not thread-safe; a call while a statement of the session is executing (from a value
/// converter) throws <see cref="InvalidOperationException"/>.
/// </para>
/// <para>
/// <b>Reads and data aliasing.</b> Every read queries the database without consulting any cache
/// and returns new untracked instances, so two reads of one row yield two distinct objects and code
/// must compare identifiers rather than references. Collections receive detached uninitialized bags
/// whose first read or <c>Add</c> throws <see cref="LazyInitializationException"/>, and many-to-one
/// references stay unloaded unless eagerly loaded with <see cref="ICriteria{TEntity}.Fetch"/>.
/// </para>
/// <para>
/// <b>Transactions and failures.</b> Without a transaction of its own every write commits on its
/// own and reads execute directly. A failed read, a write the server rejected, and a write that
/// found no row leave the session <see cref="SessionState.Open"/> with written instances as they were
/// (an unset tenant, filled before a write statement, stays filled); a write whose outcome is
/// unknown (a lost connection, a timeout after the statement was sent, or a provider that reports no
/// row count) leaves it <see cref="SessionState.Faulted"/>: the job must dispose it and re-read what
/// it needs. Inside a transaction begun by <see cref="BeginTransaction"/> a failed driver call on a
/// read or write makes the transaction rollback-only, and a rollback leaves the session open;
/// instances written inside a transaction that rolls back keep what the session did to them (an
/// advanced version, a stored generated version, a filled tenant), so a job that retries re-reads
/// them first. Over a supplied transaction (ADR-0018) any failed database call (write or read)
/// faults the session (<see cref="SessionState.Faulted"/>) and the application rolls back.
/// </para>
/// <para>
/// <b>Asynchronous errors.</b> Both async reads and async writes follow <see cref="ISession"/>'s
/// rule: every usage error (a null argument, an unmapped entity or mismatched identifier type, a
/// refused write or unsupported <see cref="LockMode"/>, a row lock outside a user transaction, a
/// tenant mismatch on a write or an explicit global session reading a tenanted entity, a call while
/// a statement executes, or a disposed or faulted session) throws from the call before a task is
/// returned; every other failure (including statement preparation failures during async reads and
/// any driver, tenant-row verification, or hydration error) faults the returned task. A cancelled
/// token returns a cancelled task and sends and fills nothing.
/// </para>
/// <para>
/// Collections are ignored on writes: neither inserts nor deletes cascade to their members.
/// References are written as the foreign key they hold and never cascaded, so a job writes parents
/// before children.
/// </para>
/// </remarks>
public interface IStatelessSession : IDisposable, IAsyncDisposable
{
    /// <summary>Gets the lifecycle of the session; reading it never throws.</summary>
    SessionState State { get; }

    /// <summary>Gets the tenant the session is bound to, or <see langword="null"/> when it has none.</summary>
    TenantIdentifier? TenantIdentifier { get; }

    /// <summary>
    /// Gets an untracked entity by its identifier (ADR-0033, Decision 5): every call queries the
    /// database and returns a new instance, or <see langword="null"/> when no visible row exists.
    /// </summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <typeparam name="TId">The identifier type of <typeparamref name="TEntity"/>'s mapping.</typeparam>
    /// <param name="id">The identifier.</param>
    /// <returns>A fresh untracked entity, or <see langword="null"/>.</returns>
    /// <exception cref="InvalidOperationException">
    /// The entity is not mapped, its mapping is identified by another type, the session is an
    /// explicit global session reading a tenant-scoped entity, a statement of the session is
    /// executing, or the session must be discarded.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    [SuppressMessage(
        "Naming",
        "CA1716:Identifiers should not match keywords",
        Justification = "ADR-0004 Decision 6 and ADR-0033 Decision 1 name it Get; Torpor targets C# consumers."
    )]
    TEntity? Get<TEntity, TId>(TId id)
        where TEntity : class
        where TId : notnull, IEquatable<TId>;

    /// <summary>Gets an untracked entity by its identifier, asynchronously; see <see cref="Get{TEntity, TId}(TId)"/>.</summary>
    /// <remarks>Usage errors throw from the call, other failures fault the task: see <see cref="IStatelessSession"/>.</remarks>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <typeparam name="TId">The identifier type of <typeparamref name="TEntity"/>'s mapping.</typeparam>
    /// <param name="id">The identifier.</param>
    /// <param name="cancellationToken">Cancels the statement; a cancelled token sends nothing.</param>
    /// <returns>A fresh untracked entity, or <see langword="null"/>.</returns>
    ValueTask<TEntity?> GetAsync<TEntity, TId>(
        TId id,
        CancellationToken cancellationToken = default
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId>;

    /// <summary>
    /// Gets an untracked entity by its identifier and locks its row until the transaction ends
    /// (ADR-0033, Decision 5). With <see cref="LockMode.None"/> it is <see cref="Get{TEntity, TId}(TId)"/>;
    /// <see cref="LockMode.Force"/> is refused.
    /// </summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <typeparam name="TId">The identifier type of <typeparamref name="TEntity"/>'s mapping.</typeparam>
    /// <param name="id">The identifier.</param>
    /// <param name="lockMode">The lock to acquire on the row.</param>
    /// <returns>A fresh untracked entity, or <see langword="null"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="lockMode"/> is not a defined value.</exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="lockMode"/> is <see cref="LockMode.Force"/>, a locking mode was requested
    /// outside a user transaction, or a usage error occurred.
    /// </exception>
    [SuppressMessage(
        "Naming",
        "CA1716:Identifiers should not match keywords",
        Justification = "ADR-0020 and ADR-0033 name it Get; Torpor targets C# consumers."
    )]
    TEntity? Get<TEntity, TId>(TId id, LockMode lockMode)
        where TEntity : class
        where TId : notnull, IEquatable<TId>;

    /// <summary>Gets an untracked entity with a row lock, asynchronously; see <see cref="Get{TEntity, TId}(TId, LockMode)"/>.</summary>
    /// <remarks>Usage errors throw from the call, other failures fault the task: see <see cref="IStatelessSession"/>.</remarks>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <typeparam name="TId">The identifier type of <typeparamref name="TEntity"/>'s mapping.</typeparam>
    /// <param name="id">The identifier.</param>
    /// <param name="lockMode">The lock to acquire on the row.</param>
    /// <param name="cancellationToken">Cancels the statement; a cancelled token sends nothing.</param>
    /// <returns>A fresh untracked entity, or <see langword="null"/>.</returns>
    ValueTask<TEntity?> GetAsync<TEntity, TId>(
        TId id,
        LockMode lockMode,
        CancellationToken cancellationToken = default
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId>;

    /// <summary>
    /// Re-reads the row of <paramref name="entity"/> by its identifier and overwrites every member
    /// except its key, resetting loaded many-to-one references to unloaded keys and leaving
    /// collections untouched (ADR-0033, Decision 1).
    /// </summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="entity">The instance to refresh.</param>
    /// <exception cref="ArgumentNullException"><paramref name="entity"/> is null.</exception>
    /// <exception cref="ObjectNotFoundException">No row with the entity's identifier is visible to the session.</exception>
    /// <exception cref="TenantMismatchException">The row returned for <paramref name="entity"/> belongs to another tenant.</exception>
    /// <exception cref="InvalidOperationException">
    /// The entity type is not mapped, the session is an explicit global session refreshing a
    /// tenant-scoped entity, a statement of the session is executing, or the session must be
    /// discarded.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    void Refresh<TEntity>(TEntity entity)
        where TEntity : class;

    /// <summary>Re-reads the row of <paramref name="entity"/>, asynchronously; see <see cref="Refresh{TEntity}(TEntity)"/>.</summary>
    /// <remarks>Usage errors throw from the call, other failures fault the task: see <see cref="IStatelessSession"/>.</remarks>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="entity">The instance to refresh.</param>
    /// <param name="cancellationToken">Cancels the statement; a cancelled token sends nothing.</param>
    /// <returns>A task that completes when the instance is refreshed.</returns>
    ValueTask RefreshAsync<TEntity>(TEntity entity, CancellationToken cancellationToken = default)
        where TEntity : class;

    /// <summary>
    /// Re-reads the row of <paramref name="entity"/> with a row lock (ADR-0033, Decision 1). With
    /// <see cref="LockMode.None"/> it is <see cref="Refresh{TEntity}(TEntity)"/>;
    /// <see cref="LockMode.Force"/> is refused.
    /// </summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="entity">The instance to refresh.</param>
    /// <param name="lockMode">The lock to acquire on the row.</param>
    void Refresh<TEntity>(TEntity entity, LockMode lockMode)
        where TEntity : class;

    /// <summary>Re-reads the row of <paramref name="entity"/> with a row lock, asynchronously; see <see cref="Refresh{TEntity}(TEntity, LockMode)"/>.</summary>
    /// <remarks>Usage errors throw from the call, other failures fault the task: see <see cref="IStatelessSession"/>.</remarks>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="entity">The instance to refresh.</param>
    /// <param name="lockMode">The lock to acquire on the row.</param>
    /// <param name="cancellationToken">Cancels the statement; a cancelled token sends nothing.</param>
    /// <returns>A task that completes when the instance is refreshed.</returns>
    ValueTask RefreshAsync<TEntity>(
        TEntity entity,
        LockMode lockMode,
        CancellationToken cancellationToken = default
    )
        where TEntity : class;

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
    /// <remarks>Usage errors throw from the call, other failures fault the task: see <see cref="IStatelessSession"/>.</remarks>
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
    /// <remarks>Usage errors throw from the call, other failures fault the task: see <see cref="IStatelessSession"/>.</remarks>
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
    /// <remarks>Usage errors throw from the call, other failures fault the task: see <see cref="IStatelessSession"/>.</remarks>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="entity">The entity.</param>
    /// <param name="cancellationToken">Cancels the statement.</param>
    /// <returns>A task that completes when the row is deleted.</returns>
    ValueTask DeleteAsync<TEntity>(TEntity entity, CancellationToken cancellationToken = default)
        where TEntity : class;

    /// <summary>
    /// Creates an immutable criteria query that reads untracked entities; references may be
    /// fetched, while collections are refused by <see cref="ICriteria{TEntity}.Fetch"/> (ADR-0033, Decision 5).
    /// </summary>
    ICriteria<TEntity> Query<TEntity>()
        where TEntity : class;

    /// <summary>
    /// Builds a native SQL query or command from an interpolated string (ADR-0006, Decision 3;
    /// ADR-0033, Decision 5): the literal text is SQL, every hole is a typed parameter, and entity
    /// results hydrate untracked without flushing.
    /// </summary>
    /// <param name="sql">The interpolated SQL; the compiler builds the handler.</param>
    /// <returns>The query, ready to run once.</returns>
    ISQLQuery CreateSQLQuery([InterpolatedStringHandlerArgument("")] ref SqlQueryHandler sql);

    /// <summary>
    /// Prepares the command of a native query for <see cref="SqlQueryHandler"/>, after checking
    /// that the session is usable. A decorator forwards it to its inner session with
    /// <see cref="CreateSQLQuery"/>; user code does not call it.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    PreparedSqlQuery PrepareSQLQuery();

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
