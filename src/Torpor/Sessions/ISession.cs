using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Queries.Criteria;

namespace Torpor.Sessions;

/// <summary>
/// A unit of work over one database connection: an identity map of the entities it loaded or was
/// given, and the changes to write back to them on <see cref="Flush"/>.
/// </summary>
/// <remarks>
/// <para>
/// A session is <b>not thread-safe</b>: use it from one logical flow at a time and do not start an
/// operation while another, including an asynchronous one, is still running. Open one session per
/// unit of work from a shared <see cref="SessionFactory"/>, which is thread-safe.
/// </para>
/// <para>
/// The connection is opened on first use and released by <see cref="IDisposable.Dispose"/> or
/// <see cref="IAsyncDisposable.DisposeAsync"/>. Any member called after that throws
/// <see cref="ObjectDisposedException"/>, except for lifecycle and policy getters.
/// </para>
/// <para>
/// After a transaction of the session rolls back (an explicit rollback, or disposing it without a
/// commit), a commit or rollback fails with an unknown outcome, an autocommit write ends with an
/// unknown outcome or fails to verify its returned version, or accepting flushed entries fails after
/// the writes ran, its state is <see cref="SessionState.Faulted"/> and the session must be
/// discarded: its snapshots may describe writes the database does not hold (or vice versa), so
/// operations except dispose throw <see cref="InvalidOperationException"/>. Reading
/// <see cref="State"/> or <see cref="FlushMode"/> never throws.
/// </para>
/// <para>
/// A session opened with <see cref="SessionFactory.WithOptions"/> over a connection and a
/// transaction the application supplied (ADR-0018) lives at most as long as that transaction.
/// Torpor never opens, closes, commits, rolls back or disposes either, and
/// <see cref="BeginTransaction"/> throws. Disposing the session never writes: call
/// <see cref="Flush"/> before the application commits. After a failed flush or a failed driver call
/// inside it, its state is <see cref="SessionState.Faulted"/>, the session must be discarded and
/// the application must roll back. Only a usage error
/// leaves it usable, and, for a read, a client-side failure before the driver call (preparing,
/// binding, a converter) or a hydration failure. Any failure in a flush's write phase, and any
/// failed driver call of a read, discards it.
/// </para>
/// <para>
/// The session never reopens its connection. Once the connection that opened is no longer open
/// (the server ended it, or the network failed), every operation that needs it, a
/// <see cref="Get{TEntity, TId}(TId)"/> that misses the identity map, a flush with pending writes or
/// <see cref="BeginTransaction"/>, throws <see cref="InvalidOperationException"/> before any I/O.
/// The lost connection alone does not change <see cref="State"/> to <see cref="SessionState.Faulted"/>:
/// identity-map hits and <see cref="Add{TEntity}"/> keep working,
/// and a refused write stays pending. Dispose it and open a new one to reach the database again.
/// </para>
/// <para>
/// <b>Wrappable, not fakeable, for native SQL.</b> A decorator (logging, tracing, tenancy) forwards
/// <see cref="PrepareSQLQuery"/> and <see cref="CreateSQLQuery"/> to the same inner session, and
/// repeats <c>[InterpolatedStringHandlerArgument("")]</c> on its own <c>CreateSQLQuery</c>. A fake
/// that wraps no real session cannot build a query: its <see cref="PrepareSQLQuery"/> throws
/// <see cref="NotSupportedException"/>. A query needs the session's connection, transaction and
/// value conversions, so tests run a real session over fake ADO.NET classes.
/// </para>
/// </remarks>
public interface ISession : IDisposable, IAsyncDisposable
{
    /// <summary>Gets the lifecycle state. Reading it never throws, including after disposal.</summary>
    SessionState State { get; }

    /// <summary>Gets the fixed tenant, or null for a global-only session.</summary>
    MultiTenancy.TenantIdentifier? TenantIdentifier { get; }

    /// <summary>
    /// Gets or sets when the session flushes on its own: before native queries and commands, and
    /// before a commit (<see cref="Sessions.FlushMode"/>). <see cref="FlushMode.Auto"/> by default.
    /// It can change at any time; the next statement or commit follows the new mode.
    /// </summary>
    /// <remarks>
    /// Reading it never throws, even on a disposed or discarded session; setting it does.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value set is not a defined mode.</exception>
    /// <exception cref="InvalidOperationException">Set on a session that must be discarded.</exception>
    /// <exception cref="ObjectDisposedException">Set on a disposed session.</exception>
    FlushMode FlushMode { get; set; }

    /// <summary>
    /// Gets or sets whether the entities the session loads are read-only unless a call says otherwise
    /// (ADR-0032): <c>Get</c>, criteria, native and generated queries, their fetches, lazy and batched
    /// collection loads and <c>Initialize</c>. <see langword="false"/> by default. A criteria or a
    /// native query says otherwise with its own <c>SetReadOnly</c>, in both directions, and a
    /// <c>[Sql]</c> method with <c>ReadOnly = true</c> reads read-only. Changing it changes no entity
    /// already tracked, and it can change at any time; an entity added with
    /// <see cref="Add{TEntity}"/> is writable whatever it says.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A read-only entity is tracked (the identity map returns it, its lazy collections load and
    /// <see cref="Delete{TEntity}"/> deletes it) but keeps no snapshot, so the session never compares
    /// it and <b>never writes a change made to it</b>: the change is ignored without notice. A changed
    /// collection of a read-only entity is refused by the next flush instead.
    /// </para>
    /// <para>
    /// A writable <c>Get</c> or query the application runs that meets a read-only instance makes it
    /// writable (a promotion), taking its current state, its collections' membership included, as
    /// the state to compare with; a lazy or batched load and <c>Initialize</c> do not.
    /// </para>
    /// <para>Reading it never throws, even on a disposed or discarded session; setting it does.</para>
    /// </remarks>
    /// <exception cref="InvalidOperationException">Set on a session that must be discarded.</exception>
    /// <exception cref="ObjectDisposedException">Set on a disposed session.</exception>
    bool DefaultReadOnly { get; set; }

    /// <summary>Tells whether a tracked instance is read-only (ADR-0032). Performs no I/O.</summary>
    /// <remarks>An instance marked for deletion answers too: its mode returns with it if the delete is cancelled.</remarks>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="entity">The instance, compared by reference.</param>
    /// <returns>Whether the session keeps no snapshot of the instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="entity"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The entity has no mapping in the factory, the session does not track the instance, or the
    /// session must be discarded.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    bool IsReadOnly<TEntity>(TEntity entity)
        where TEntity : class;

    /// <summary>
    /// Makes a tracked instance read-only or writable (ADR-0032). Performs no I/O. Read-only drops
    /// the state the session compares it with, so a change made before is not written; writable
    /// verifies its tenant and takes its current state, its collections' membership included, as the
    /// state to compare with, so a change made while it was read-only is not written either, and a
    /// change made afterwards is.
    /// </summary>
    /// <remarks>An instance marked for deletion accepts the call: its mode returns with it if the delete is cancelled.</remarks>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="entity">The instance, compared by reference.</param>
    /// <param name="readOnly"><see langword="true"/> for read-only, <see langword="false"/> for writable.</param>
    /// <exception cref="ArgumentNullException"><paramref name="entity"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The entity has no mapping in the factory, the session does not track the instance, a flush
    /// is writing it (its version-only update as the owner of a changed collection included), or the
    /// session must be discarded.
    /// </exception>
    /// <exception cref="TenantMismatchException">Made writable, the instance belongs to another tenant; it stays read-only.</exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    [SuppressMessage(
        "Naming",
        "CA1716:Identifiers should not match keywords",
        Justification = "ADR-0032 Decision 1 keeps NHibernate's parameter name; Torpor targets C# consumers."
    )]
    void SetReadOnly<TEntity>(TEntity entity, bool readOnly)
        where TEntity : class;

    /// <summary>Tells whether flushing now would write an insert, update or delete.</summary>
    /// <remarks>
    /// Inspects snapshots and collection cascades without I/O or changes to tracking. A state the flush
    /// would refuse, such as a replaced many-to-many list, answers <see langword="true"/>.
    /// </remarks>
    /// <returns>Whether the session has unsaved writes.</returns>
    /// <exception cref="InvalidOperationException">The session is faulted and must be discarded.</exception>
    /// <exception cref="ObjectDisposedException">The session has been disposed.</exception>
    bool IsDirty();

    /// <summary>
    /// Gets an entity by its identifier: from the identity map when it is tracked, otherwise from
    /// the database, after which it is tracked.
    /// </summary>
    /// <remarks>
    /// Inside an explicit transaction, an exception from the driver while it loads the row
    /// (executing the query, reading the row or closing the reader, a cancellation included) makes
    /// the transaction rollback-only: its commit throws, and it can only be rolled back or
    /// disposed. A failure before the query is sent, or while the row becomes the entity (a
    /// converter, a value of the wrong type), leaves it committable.
    /// <para>
    /// Outside a transaction, when closing the reader fails after the row was read, the call throws
    /// but the entity built from that row stays tracked, so the next <c>Get</c> of that identifier
    /// returns it from the identity map. The statement ran in autocommit, so the row was
    /// committed data.
    /// </para>
    /// <para>
    /// The identity map compares identifiers with <see cref="System.Collections.Generic.EqualityComparer{T}.Default"/>,
    /// not with the database's collation. Under a case-insensitive collation, <c>Get("ABC")</c>
    /// returns the row stored as <c>"abc"</c>, tracked under <c>"abc"</c>: the instance already
    /// tracked for <c>"abc"</c> when there is one. A repeated <c>Get("ABC")</c> still queries the
    /// database each time, because <c>"ABC"</c> itself is never tracked. An entity added as
    /// <c>"ABC"</c> and a <c>Get("abc")</c> of the same row give two instances.
    /// </para>
    /// </remarks>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <typeparam name="TId">The identifier type of <typeparamref name="TEntity"/>'s mapping.</typeparam>
    /// <param name="id">The identifier.</param>
    /// <returns>The entity, or <see langword="null"/> when no row has that identifier.</returns>
    /// <exception cref="InvalidOperationException">
    /// The entity has no mapping in the factory, its mapping is identified by another type, the
    /// session must be discarded, or, on an identity-map miss, the session's connection opened and
    /// is no longer open.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    [SuppressMessage(
        "Naming",
        "CA1716:Identifiers should not match keywords",
        Justification = "ADR-0004 Decision 6 names it Get; Torpor targets C# consumers."
    )]
    TEntity? Get<TEntity, TId>(TId id)
        where TEntity : class
        where TId : notnull, IEquatable<TId>;

    /// <summary>
    /// Gets an entity by its identifier, asynchronously. An identity-map hit completes
    /// synchronously and does not allocate.
    /// </summary>
    /// <remarks>
    /// Usage errors (a disposed or discarded session, an unregistered entity, a wrong identifier
    /// type) throw synchronously from the call instead of faulting the returned task, which keeps
    /// the hit path free of a state machine. Any other failure, preparing the query (the binder, a
    /// converter) included, faults the returned task. A cancelled token yields a cancelled task,
    /// even on a hit. A driver error inside an explicit transaction makes it rollback-only, and a
    /// row read before a failed close stays tracked outside one, as in
    /// <see cref="Get{TEntity, TId}(TId)"/>.
    /// </remarks>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <typeparam name="TId">The identifier type of <typeparamref name="TEntity"/>'s mapping.</typeparam>
    /// <param name="id">The identifier.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The entity, or <see langword="null"/> when no row has that identifier.</returns>
    /// <exception cref="InvalidOperationException">
    /// The entity has no mapping in the factory, its mapping is identified by another type, the
    /// session must be discarded, or, on an identity-map miss, the session's connection opened and
    /// is no longer open.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    ValueTask<TEntity?> GetAsync<TEntity, TId>(
        TId id,
        CancellationToken cancellationToken = default
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId>;

    /// <summary>
    /// Gets an entity by identifier with one association loaded (ADR-0017, Decision 5): <c>Get</c>,
    /// then what the first access of <paramref name="fetch"/> would do, done eagerly. A tracked
    /// entity's uninitialized collection is initialized as <see cref="Initialize{TElement}(IEnumerable{TElement})"/> does;
    /// an untracked entity is read with its collection in one call, and neither is tracked unless
    /// both statements succeeded. It never flushes.
    /// </summary>
    /// <typeparam name="TEntity">The entity.</typeparam>
    /// <typeparam name="TId">The identifier.</typeparam>
    /// <param name="id">The identifier.</param>
    /// <param name="fetch">A generated descriptor of the entity, from <c>&lt;Stem&gt;Associations</c>.</param>
    /// <returns>The entity, or <see langword="null"/> when no row has the identifier or it was deleted in this session.</returns>
    /// <exception cref="ArgumentException">The descriptor does not describe the entity as the session compiled it.</exception>
    /// <exception cref="NotSupportedException">
    /// <paramref name="fetch"/> is a many-to-many of an entity this session added.
    /// </exception>
    [SuppressMessage(
        "Naming",
        "CA1716:Identifiers should not match keywords",
        Justification = "ADR-0017 Decision 5 names it Get, as the Get it extends; Torpor targets C# consumers."
    )]
    TEntity? Get<TEntity, TId>(TId id, Association<TEntity> fetch)
        where TEntity : class
        where TId : notnull, IEquatable<TId>;

    /// <summary>Gets an entity with one association loaded, asynchronously; see <see cref="Get{TEntity, TId}(TId, Association{TEntity})"/>.</summary>
    /// <typeparam name="TEntity">The entity.</typeparam>
    /// <typeparam name="TId">The identifier.</typeparam>
    /// <param name="id">The identifier.</param>
    /// <param name="fetch">A generated descriptor of the entity.</param>
    /// <param name="cancellationToken">Cancels the statements; a cancelled token returns a cancelled task before any command.</param>
    /// <returns>The entity, or <see langword="null"/>.</returns>
    /// <exception cref="NotSupportedException">
    /// <paramref name="fetch"/> is a many-to-many of an entity this session added.
    /// </exception>
    ValueTask<TEntity?> GetAsync<TEntity, TId>(
        TId id,
        Association<TEntity> fetch,
        CancellationToken cancellationToken = default
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId>;

    /// <summary>
    /// Gets an entity by its identifier and locks its row until the transaction ends (ADR-0020).
    /// With <see cref="LockMode.None"/> it is exactly <see cref="Get{TEntity, TId}(TId)"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A locking call always goes to the database, even for an entity the session tracks:
    /// </para>
    /// <list type="bullet">
    /// <item><description>
    /// An identifier the session does not track is read with the lock, and tracked;
    /// <see langword="null"/> when no row has it, or the row is not visible to the session (another
    /// tenant, row-level security).
    /// </description></item>
    /// <item><description>
    /// A tracked, loaded entity is locked by its key and, when it is versioned, its version: the
    /// tracked instance is returned, and <b>its state is neither compared nor refreshed</b>. When no
    /// row answers (its version changed, it was deleted, or it is no longer visible) the call throws
    /// <see cref="StaleObjectStateException"/> and the entity is left as it was. An unversioned
    /// entity is locked without any comparison, so its state may be older than the row it locked.
    /// </description></item>
    /// <item><description>
    /// An entity added and not yet flushed is returned without a statement: its row does not exist,
    /// and its <c>INSERT</c> will hold the row's lock until the transaction ends. An entity marked
    /// for deletion gives <see langword="null"/> without a statement, as <c>Get</c> does.
    /// </description></item>
    /// </list>
    /// <para>
    /// <see cref="LockMode.Force"/> is the exception to the first item: it applies to a tracked
    /// entity only and sends the statement that increments its version (see
    /// <see cref="LockMode.Force"/>), so a <c>Get</c> of an identifier the session does not track is
    /// refused with <see cref="InvalidOperationException"/>, and so is an entity without a version
    /// and an entity whose identifier was altered in memory. On success the entity's in-memory
    /// version is the one the row now holds, and nothing else about it changes.
    /// </para>
    /// <para>
    /// It never flushes: pending changes of the entity stay pending and are written by the next
    /// flush, in the same transaction, under the lock.
    /// </para>
    /// <para>
    /// A lock that cannot be taken is the driver's exception, unchanged (PostgreSQL:
    /// <c>PostgresException</c> with <c>SqlState</c> <c>55P03</c> for
    /// <see cref="LockMode.UpgradeNoWait"/> and for a <c>lock_timeout</c>). Like any failed driver
    /// call inside a transaction, and like a <see cref="StaleObjectStateException"/>, it makes the
    /// session's transaction rollback-only, or discards a session over a supplied transaction.
    /// </para>
    /// </remarks>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <typeparam name="TId">The identifier type of <typeparamref name="TEntity"/>'s mapping.</typeparam>
    /// <param name="id">The identifier.</param>
    /// <param name="lockMode">The lock to take on the row.</param>
    /// <returns>The entity, or <see langword="null"/> when no visible row has that identifier or it is marked for deletion.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="lockMode"/> is not a defined value; thrown whatever the session's state.</exception>
    /// <exception cref="InvalidOperationException">
    /// A lock was asked for and the session has no transaction: begin one, because a lock lasts until
    /// its transaction ends. With <see cref="LockMode.Force"/>, also: the entity has no version, the
    /// identifier is not tracked, or the tracked entity's identifier was altered in memory. Also
    /// every reason <see cref="Get{TEntity, TId}(TId)"/> gives.
    /// </exception>
    /// <exception cref="StaleObjectStateException">The row of a tracked entity is gone, changed or no longer visible.</exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    [SuppressMessage(
        "Naming",
        "CA1716:Identifiers should not match keywords",
        Justification = "ADR-0020 Decision 1 names it Get, as the Get it extends; Torpor targets C# consumers."
    )]
    TEntity? Get<TEntity, TId>(TId id, LockMode lockMode)
        where TEntity : class
        where TId : notnull, IEquatable<TId>;

    /// <summary>
    /// Gets an entity by its identifier and locks its row, asynchronously; see
    /// <see cref="Get{TEntity, TId}(TId, LockMode)"/>.
    /// </summary>
    /// <remarks>
    /// Usage errors (an undefined mode, no transaction, a disposed or discarded session, a call while
    /// another statement of the session reads) throw synchronously from the call. Any other failure
    /// faults the returned task. A cancelled token yields a cancelled task and sends nothing.
    /// </remarks>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <typeparam name="TId">The identifier type of <typeparamref name="TEntity"/>'s mapping.</typeparam>
    /// <param name="id">The identifier.</param>
    /// <param name="lockMode">The lock to take on the row.</param>
    /// <param name="cancellationToken">Cancels the statement.</param>
    /// <returns>The entity, or <see langword="null"/> when no visible row has that identifier or it is marked for deletion.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="lockMode"/> is not a defined value.</exception>
    /// <exception cref="InvalidOperationException">A lock was asked for and the session has no transaction.</exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    ValueTask<TEntity?> GetAsync<TEntity, TId>(
        TId id,
        LockMode lockMode,
        CancellationToken cancellationToken = default
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId>;

    /// <summary>
    /// Locks the row of an entity this session tracks until the transaction ends (ADR-0020), with
    /// the statement and the outcomes of <see cref="Get{TEntity, TId}(TId, LockMode)"/> for a
    /// tracked entity. With <see cref="LockMode.None"/> it does nothing, whatever the entity.
    /// </summary>
    /// <remarks>
    /// The row is locked by its key and, for a versioned entity, its version; the entity's state is
    /// neither compared nor refreshed. An entity added and not yet flushed needs no statement. Unlike
    /// NHibernate's <c>Lock</c>, it reattaches nothing: an instance this session does not track, or
    /// one marked for deletion, is refused. With the <see cref="LockMode.Upgrade"/> modes, an
    /// instance whose identifier was altered in memory is locked by the key it is tracked under, and
    /// the next flush still refuses the altered identifier. It never flushes. With
    /// <see cref="LockMode.Force"/> the statement is the version-only update of the explicit
    /// increment, which binds the instance's current key, so an altered identifier is refused at
    /// once with <see cref="InvalidOperationException"/>, as is an entity without a version; on
    /// success the in-memory version is the one the row now holds.
    /// </remarks>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="entity">The entity.</param>
    /// <param name="lockMode">The lock to take on the row.</param>
    /// <exception cref="ArgumentNullException"><paramref name="entity"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="lockMode"/> is not a defined value; thrown whatever the session's state.</exception>
    /// <exception cref="InvalidOperationException">
    /// The session has no transaction, the entity is not tracked by this session or is marked for
    /// deletion, the entity has no mapping in the factory, the mode is <see cref="LockMode.Force"/>
    /// and the entity has no version or its identifier was altered in memory, or the session must
    /// be discarded.
    /// </exception>
    /// <exception cref="StaleObjectStateException">The entity's row is gone, changed or no longer visible.</exception>
    /// <exception cref="ObjectDisposedException"><paramref name="lockMode"/> is not <see cref="LockMode.None"/> and the session is disposed; with <see cref="LockMode.None"/> the call returns before any check of the session.</exception>
    [SuppressMessage(
        "Naming",
        "CA1716:Identifiers should not match keywords",
        Justification = "ADR-0020 Decision 1 keeps NHibernate's name, Lock; Torpor targets C# consumers."
    )]
    void Lock<TEntity>(TEntity entity, LockMode lockMode)
        where TEntity : class;

    /// <summary>Locks the row of a tracked entity, asynchronously; see <see cref="Lock{TEntity}(TEntity, LockMode)"/>.</summary>
    /// <remarks>
    /// Usage errors (a null entity, an undefined mode, no transaction, an entity that is not tracked,
    /// a disposed or discarded session) throw synchronously from the call. Any other failure faults
    /// the returned task. A cancelled token yields a cancelled task and sends nothing.
    /// </remarks>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="entity">The entity.</param>
    /// <param name="lockMode">The lock to take on the row.</param>
    /// <param name="cancellationToken">Cancels the statement.</param>
    /// <returns>A task that completes once the row is locked.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="entity"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="lockMode"/> is not a defined value.</exception>
    /// <exception cref="InvalidOperationException">The session has no transaction, or the entity is not tracked by this session.</exception>
    /// <exception cref="ObjectDisposedException"><paramref name="lockMode"/> is not <see cref="LockMode.None"/> and the session is disposed; with <see cref="LockMode.None"/> the call returns before any check of the session.</exception>
    ValueTask LockAsync<TEntity>(
        TEntity entity,
        LockMode lockMode,
        CancellationToken cancellationToken = default
    )
        where TEntity : class;

    /// <summary>
    /// Tracks a new entity so the next flush inserts it. Performs no I/O. Adding the instance the
    /// session already tracks does nothing.
    /// </summary>
    /// <remarks>
    /// A tenant-scoped entity whose tenant is unset is filled with the session's tenant when the
    /// <c>Add</c> admits it; one that carries another tenant is refused with
    /// <see cref="TenantMismatchException"/>. A refused <c>Add</c> tracks nothing and leaves the
    /// entity's tenant as it was (ADR-0013, Decision 4). Adding a tracked instance again fills
    /// nothing: it throws <see cref="TenantMismatchException"/> when the instance's tenant was
    /// cleared or changed since, or when a loaded many-to-one target carries another tenant.
    /// </remarks>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="entity">The entity.</param>
    /// <exception cref="InvalidOperationException">
    /// The entity has no mapping in the factory, another instance with the same identifier is
    /// tracked, or the session must be discarded.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    void Add<TEntity>(TEntity entity)
        where TEntity : class;

    /// <summary>
    /// Marks an entity for deletion, so the next flush deletes its row. Performs no I/O, which is
    /// why it has no asynchronous form.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Until the flush, <c>Get</c> of the entity's identifier returns <see langword="null"/> without
    /// a query, and changes to the instance are not written. <see cref="Add{TEntity}"/> of the same
    /// instance cancels the delete. Deleting an entity that was added and not yet flushed cancels its
    /// insert and sends no SQL. Deleting twice does nothing the second time.
    /// </para>
    /// <para>
    /// A tracked tenant-scoped entity is verified first, also when the delete only cancels an
    /// insert: its tenant must be set and be the session's, and so must the tenant of every loaded
    /// many-to-one target, or <see cref="TenantMismatchException"/> is thrown. A new entity that
    /// points at a parent that was not added yet is therefore deleted after that parent is added,
    /// or after the reference is dropped (ADR-0013, Decision 6).
    /// </para>
    /// <para>
    /// An instance the session does not track is deleted by its identifier, without loading the row;
    /// an unchecked, unversioned delete tolerates a missing row. Tenant-scoped or versioned deletes
    /// require one affected row: a missing or foreign-tenant row throws
    /// <see cref="StaleObjectStateException"/> at flush. See ADR-0007 and ADR-0013 for the
    /// deviations from NHibernate.
    /// </para>
    /// <para>
    /// Such an instance of a tenant-scoped entity needs only its identifier. A tenant that is unset
    /// is taken from the session: the instance is filled with it, as <see cref="Add{TEntity}"/>
    /// fills a new entity. The <c>DELETE</c> is qualified by the session's tenant whatever the
    /// instance holds, so an identifier that belongs to another tenant affects no row, throws
    /// <see cref="StaleObjectStateException"/> at flush and deletes nothing. An instance that
    /// carries another tenant is refused with <see cref="TenantMismatchException"/> before any SQL,
    /// and left as it was.
    /// </para>
    /// <para>
    /// The flush writes every insert, then every update, then every delete, within one entity type
    /// too. Deleting a row and adding another with a different identifier that reuses a
    /// <c>UNIQUE</c> non-key value therefore fails on the insert (as in NHibernate); flush between
    /// the <c>Delete</c> and the <see cref="Add{TEntity}"/>.
    /// </para>
    /// </remarks>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="entity">The entity.</param>
    /// <exception cref="ArgumentNullException"><paramref name="entity"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The entity has no mapping in the factory, another instance with the same identifier is
    /// tracked or being read by a query, a flush is writing the entity, or the session must be
    /// discarded.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    void Delete<TEntity>(TEntity entity)
        where TEntity : class;

    /// <summary>
    /// Tells whether the session tracks this instance, compared by reference, not by identifier
    /// (ADR-0031, Decision 4). Performs no I/O.
    /// </summary>
    /// <remarks>
    /// <see langword="true"/> for an entity that was added or loaded; <see langword="false"/> for
    /// another instance with the same identifier, an evicted instance, and an entity marked for
    /// deletion (as <c>Get</c> answers <see langword="null"/> for it). An instance whose identifier
    /// was altered in memory is still found. Answering costs one identity-map lookup for an instance
    /// tracked under its identifier, and a scan of the tracked entities of its type otherwise.
    /// </remarks>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="entity">The instance.</param>
    /// <returns>Whether the session tracks the instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="entity"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The entity has no mapping in the factory, the session is flushing or checking whether it is
    /// dirty (a call from code the flush runs), or the session must be discarded.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    bool Contains<TEntity>(TEntity entity)
        where TEntity : class;

    /// <summary>
    /// Stops tracking an entity and <b>discards its pending changes</b>, as NHibernate's
    /// <c>Evict</c> does (ADR-0031, Decision 2): the next flush writes nothing for it, whether it was
    /// added, changed or marked for deletion. Performs no I/O. An instance the session does not
    /// track is ignored.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The session keeps no reference to the evicted instance. A later <c>Get</c> of its identifier
    /// reads the row into a new instance. Used again, the evicted instance is one the session does
    /// not track: <see cref="Delete{TEntity}"/> deletes its row by identifier,
    /// <see cref="Add{TEntity}"/> inserts it as a new entity (which fails on the key while the row
    /// exists), and <see cref="Lock{TEntity}"/> refuses it. There is no re-attach.
    /// </para>
    /// <para>
    /// Its collections are detached: an uninitialized one throws
    /// <see cref="LazyInitializationException"/> when read; an initialized one keeps its members.
    /// The members in memory of a collection mapped with <see cref="Mapping.Cascade.All"/>, and the
    /// members it was read with that were removed from it since, are evicted with it, recursively;
    /// an uninitialized collection is not loaded for that. References
    /// are neither cascaded nor changed.
    /// </para>
    /// <para>
    /// It verifies no tenant, releases no database lock (a locked row stays locked until the
    /// transaction ends) and does not change <see cref="State"/>. After a failed flush that left the
    /// session usable, it drops the entity whose write failed so the others can be flushed.
    /// </para>
    /// </remarks>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="entity">The instance.</param>
    /// <exception cref="ArgumentNullException"><paramref name="entity"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The entity has no mapping in the factory, the session is flushing or checking whether it is
    /// dirty, a statement of the session is executing (a call from a converter), or the session
    /// must be discarded.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    void Evict<TEntity>(TEntity entity)
        where TEntity : class;

    /// <summary>
    /// Evicts every entity the session tracks and discards every pending insert, update and delete
    /// (ADR-0031, Decision 4). Performs no I/O.
    /// </summary>
    /// <remarks>
    /// Each entity is evicted as <see cref="Evict{TEntity}"/> evicts it. Inside a transaction, the
    /// writes already flushed stay in it: <c>Clear</c> neither commits nor rolls back, and locks
    /// stay held. The flush mode, the transaction, the connection and <see cref="State"/> do not
    /// change. The session keeps the capacity it grew to, so a loop that clears after each page
    /// reuses it.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// The session is flushing or checking whether it is dirty, a statement of the session is
    /// executing, or the session must be discarded (clearing does not make it usable again).
    /// </exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    void Clear();

    /// <summary>
    /// Writes pending changes: inserts added entities, updates only the changed columns of tracked
    /// ones, and deletes the removed ones, in that order. A clean entity issues no command, and a
    /// flush with nothing to write opens neither a connection nor a transaction.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Outside an explicit transaction a flush is all-or-nothing in the database and in memory. How
    /// it gets there depends on the provider's
    /// <see cref="Sql.Providers.DatabaseProvider.WriteBatching"/>. Two or more writes go in one
    /// batch with nothing around it when the driver applies a batch atomically
    /// (<see cref="Sql.Providers.WriteBatching.Atomic"/>, as Npgsql does), or otherwise in an
    /// implicit transaction committed at the end, as one batch or one command per write. If a write
    /// in the implicit transaction fails, it rolls back and every change stays pending, so the
    /// flush can simply be retried. If the commit itself fails, or the rollback does, the outcome
    /// is unknown: the original exception propagates and the session must be discarded, so no retry
    /// can write the same rows twice.
    /// </para>
    /// <para>
    /// A single write runs in autocommit, with no transaction: one statement is atomic on its own,
    /// and it saves the commit round trip. An atomic batch is settled the same way. If it fails
    /// before it is sent (the connection does not open, the command cannot be prepared, or the
    /// token is cancelled first), every change stays pending. If the provider's
    /// <see cref="Sql.Providers.DatabaseProvider.FailureClassifier"/> recognizes an error the
    /// server reported (by default a <see cref="System.Data.Common.DbException"/> whose SQLSTATE
    /// rejects the statement, possibly wrapped, as in a server-side cancellation; see
    /// <see cref="Sql.Failures.SqlStateFailureClassifier"/>) and the connection stays open, the
    /// database applied nothing and every change stays pending, as above. Any other failure,
    /// including a classifier that throws, leaves the outcome unknown: the exception propagates and
    /// the session must be discarded.
    /// </para>
    /// <para>
    /// Inside an explicit transaction, a failed flush keeps every change pending and makes the
    /// transaction rollback-only: its commit throws, and it can only be rolled back or disposed.
    /// </para>
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// The session must be discarded, or there are writes to send and the session's connection
    /// opened and is no longer open; the writes then stay pending.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    void Flush();

    /// <summary>Writes pending changes asynchronously; see <see cref="Flush"/>.</summary>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>A task that completes when every change is written.</returns>
    /// <exception cref="InvalidOperationException">
    /// The session must be discarded, or there are writes to send and the session's connection
    /// opened and is no longer open; the writes then stay pending.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    ValueTask FlushAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Loads a lazy collection now (ADR-0009, Decision 3), so reading it later is a memory read. It
    /// does nothing for a collection that is loaded, and for the collection of an added entity, except
    /// its many-to-many list, which it refuses in the session that added it.
    /// </summary>
    /// <remarks>
    /// Pass the collection itself: the field or a property that returns it. A wrapper that hides it,
    /// such as <c>AsReadOnly()</c>, is not a collection of this session.
    /// </remarks>
    /// <typeparam name="TElement">The member entity.</typeparam>
    /// <param name="collection">The collection of an entity this session loaded.</param>
    /// <exception cref="ArgumentNullException"><paramref name="collection"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="collection"/> is not a collection Torpor manages, or belongs to another session.
    /// </exception>
    /// <exception cref="LazyInitializationException">The session is disposed and the collection is not loaded, as reading it would throw.</exception>
    /// <exception cref="InvalidOperationException">The session must be discarded.</exception>
    /// <exception cref="NotSupportedException">
    /// <paramref name="collection"/> is the many-to-many list of an entity this session added.
    /// </exception>
    void Initialize<TElement>(IEnumerable<TElement> collection);

    /// <summary>Loads a lazy collection asynchronously; see <see cref="Initialize{TElement}(IEnumerable{TElement})"/>.</summary>
    /// <typeparam name="TElement">The member entity or element value.</typeparam>
    /// <param name="collection">The collection of an entity this session loaded.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>
    /// A task that completes when the members are in memory; it faults with
    /// <see cref="LazyInitializationException"/> when the session is disposed and the collection is not loaded.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="collection"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="collection"/> is not a collection Torpor manages, or belongs to another session.
    /// </exception>
    /// <exception cref="InvalidOperationException">The session must be discarded.</exception>
    /// <exception cref="NotSupportedException">
    /// <paramref name="collection"/> is the many-to-many list of an entity this session added; it
    /// faults the task.
    /// </exception>
    ValueTask InitializeAsync<TElement>(
        IEnumerable<TElement> collection,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Loads an association of an entity now (ADR-0022, Decision 4): the target of a many-to-one
    /// reference, written into the owner's field as a loaded target, or the collection of a one-to-many.
    /// This is the one way a reference loads: reading it never runs a query. Prefer
    /// <see cref="InitializeAsync{TEntity}(TEntity, Association{TEntity}, CancellationToken)"/>; this form blocks the
    /// thread on I/O, which is the caller's explicit choice, never a getter's.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A reference that holds no target or a loaded one is left alone. A key whose target the session
    /// tracks costs no statement. The call never flushes and is refused while a statement of the
    /// session reads. A key with no row visible to the session throws
    /// <see cref="ObjectNotFoundException"/> and leaves every field as it was.
    /// </para>
    /// <para>
    /// A row is matched to the key that was asked for by .NET equality of the identifier the row
    /// hydrates to. A key the database or a converter normalises (a <c>citext</c> column, a padded
    /// <c>char(n)</c>, a converter that trims or lowercases) must come back identical, or the call
    /// throws <see cref="ObjectNotFoundException"/> although the row exists. Outside an explicit
    /// transaction a failed call tracks nothing; inside one, the other targets it read stay tracked
    /// (as any read does), and still no field is written.
    /// </para>
    /// <para>
    /// The many-to-many list of an entity this session added is not fetched: the call does nothing
    /// for it, and reading it still throws <see cref="NotSupportedException"/>.
    /// </para>
    /// </remarks>
    /// <typeparam name="TEntity">The entity that owns the association.</typeparam>
    /// <param name="owner">An entity this session tracks.</param>
    /// <param name="association">The generated descriptor, such as <c>OrderAssociations.Customer</c>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="owner"/> or <paramref name="association"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The owner is not tracked by this session, or the descriptor describes another entity.</exception>
    /// <exception cref="ObjectNotFoundException">A key has no row visible to the session, or its target is marked for deletion.</exception>
    /// <exception cref="TenantMismatchException">The owner belongs to another tenant than the session's.</exception>
    /// <exception cref="InvalidOperationException">The session must be discarded, or a statement of it is reading.</exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    void Initialize<TEntity>(TEntity owner, Association<TEntity> association)
        where TEntity : class;

    /// <summary>Loads an association asynchronously; see <see cref="Initialize{TEntity}(TEntity, Association{TEntity})"/>.</summary>
    /// <typeparam name="TEntity">The entity that owns the association.</typeparam>
    /// <param name="owner">An entity this session tracks.</param>
    /// <param name="association">The generated descriptor.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>A task that completes when the field is written; a data error (a key with no row) faults it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="owner"/> or <paramref name="association"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The owner is not tracked by this session, or the descriptor describes another entity.</exception>
    /// <exception cref="TenantMismatchException">The owner belongs to another tenant than the session's.</exception>
    /// <exception cref="InvalidOperationException">The session must be discarded, or a statement of it is reading.</exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    ValueTask InitializeAsync<TEntity>(
        TEntity owner,
        Association<TEntity> association,
        CancellationToken cancellationToken = default
    )
        where TEntity : class;

    /// <summary>
    /// Loads an association of many entities in one statement (ADR-0022, Decision 4): the distinct keys
    /// no tracked target answers load with one <c>id = ANY($1)</c>, or the collections of every owner with
    /// one <c>fk = ANY($1)</c>. The same owner twice counts once. See
    /// <see cref="Initialize{TEntity}(TEntity, Association{TEntity})"/>.
    /// </summary>
    /// <typeparam name="TEntity">The entity that owns the association.</typeparam>
    /// <param name="owners">Entities this session tracks.</param>
    /// <param name="association">The generated descriptor.</param>
    /// <exception cref="ArgumentNullException"><paramref name="owners"/> or <paramref name="association"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">An owner is <see langword="null"/>, not tracked by this session, or the descriptor describes another entity.</exception>
    /// <exception cref="ObjectNotFoundException">A key has no row visible to the session, or its target is marked for deletion; the first missing key in the owners' order.</exception>
    /// <exception cref="TenantMismatchException">An owner belongs to another tenant than the session's.</exception>
    /// <exception cref="InvalidOperationException">The session must be discarded, or a statement of it is reading.</exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    void Initialize<TEntity>(IEnumerable<TEntity> owners, Association<TEntity> association)
        where TEntity : class;

    /// <summary>Loads an association of many entities asynchronously; see <see cref="Initialize{TEntity}(IEnumerable{TEntity}, Association{TEntity})"/>.</summary>
    /// <typeparam name="TEntity">The entity that owns the association.</typeparam>
    /// <param name="owners">Entities this session tracks.</param>
    /// <param name="association">The generated descriptor.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>A task that completes when every field is written; a data error (a key with no row) faults it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="owners"/> or <paramref name="association"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">An owner is <see langword="null"/>, not tracked by this session, or the descriptor describes another entity.</exception>
    /// <exception cref="TenantMismatchException">An owner belongs to another tenant than the session's.</exception>
    /// <exception cref="InvalidOperationException">The session must be discarded, or a statement of it is reading.</exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    ValueTask InitializeAsync<TEntity>(
        IEnumerable<TEntity> owners,
        Association<TEntity> association,
        CancellationToken cancellationToken = default
    )
        where TEntity : class;

    /// <summary>
    /// Begins a transaction that every command of the session joins until it completes. Its commit
    /// flushes the session first, unless <see cref="FlushMode"/> is <see cref="FlushMode.Manual"/>;
    /// its rollback discards the session.
    /// </summary>
    /// <returns>The transaction; disposing it without a commit rolls it back.</returns>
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

    /// <summary>Creates a reusable immutable typed criteria query for a mapped entity.</summary>
    ICriteria<TEntity> Query<TEntity>()
        where TEntity : class;

    /// <summary>
    /// Builds a native SQL query or command from an interpolated string, NHibernate's
    /// <c>CreateSQLQuery</c>: the literal text is SQL, and every hole is a typed parameter, so
    /// <c>session.CreateSQLQuery($"SELECT count(*) FROM orders WHERE status = {status}")</c> binds
    /// <c>status</c>, never splices it into the text. Nothing runs until a result method of the
    /// query is called.
    /// </summary>
    /// <remarks>
    /// <para>
    /// There is no <see cref="string"/> overload: a plain or concatenated string does not compile,
    /// nor does a hole with a format (<c>{x:N2}</c>). Do not write placeholders such as <c>$1</c>
    /// in the text. A hole cannot contain <see langword="await"/>; await into a local first. A NULL
    /// the driver cannot type (a <see cref="DateTime"/>) needs a cast in the text, such as
    /// <c>{at}::timestamptz</c>. See <see cref="SqlQueryHandler"/>.
    /// </para>
    /// <para>
    /// The session checks that it is usable before the first hole runs. A query that is never run
    /// is left to the garbage collector; its command was never executed, so it holds no connection
    /// or server resource.
    /// </para>
    /// </remarks>
    /// <param name="sql">The interpolated SQL; the compiler builds the handler.</param>
    /// <returns>The query, ready to run once.</returns>
    /// <exception cref="ArgumentException">
    /// The handler holds no prepared query: a default instance, or one already consumed.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The session must be discarded; another session prepared the handler (a decorator that sent
    /// <see cref="PrepareSQLQuery"/> elsewhere); or a hole's type is a mapped entity, a component or
    /// claimed by two registrations.
    /// </exception>
    /// <exception cref="NotSupportedException">
    /// A hole of an unconstrained generic type is a <see cref="Nullable{T}"/> outside the core's set
    /// that no value object registers.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    ISQLQuery CreateSQLQuery([InterpolatedStringHandlerArgument("")] ref SqlQueryHandler sql);

    /// <summary>
    /// Prepares the command of a native query for <see cref="SqlQueryHandler"/>, after checking
    /// that the session is usable. The seam a decorator forwards to its inner session, with
    /// <see cref="CreateSQLQuery"/>; user code does not call it.
    /// </summary>
    /// <returns>The query being built, bound to this session.</returns>
    /// <exception cref="InvalidOperationException">The session must be discarded.</exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    [EditorBrowsable(EditorBrowsableState.Never)]
    PreparedSqlQuery PrepareSQLQuery();
}
