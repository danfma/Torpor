# ADR-0033: A stateless session for bulk work

- **Status:** Accepted and implemented (slices 1–6: slice 1 `#125`, slice 2 `#129`, slice 3 `#134`,
  slice 4 `#135`, slice 5 `#133`, slice 6 writes `#136`, and slice 6 reads `#137`; follow-up `#140`
  (implementing `#139`) on 2026-12-17 for read-only collection `Fetch` and `IEnumerable<TEntity>` on
  the multiple-write calls; slice 8 `#142` on 2026-12-21 for single-statement `UpdateMultiple` via
  column arrays and PostgreSQL `unnest`). Every decision below is implemented as decided, except
  Question 13's internal write-seam shape (class-level `WriteExecution<TWrites>` instead of a
  per-method cursor, reported to the owner on 2026-12-16; see Decision 4): on 2026-12-11 the owner
  decided every open question, 1 to 15, with the recommended default of each (see *Open questions
  for the owner*), and confirmed two defaults that had no question of their own: `Insert` admits the
  tenant with `AcceptUnset` only (Decision 2) and `Update` of an entity mapped `Mutable(false)` is
  refused (Decision 2, item 8). On 2026-12-17 (`#139`), the owner amended Question 4 and Decision 4
  as recorded below. On 2026-12-21 (`#142`), Decision 4 was amended again for single-statement
  `UpdateMultiple` via column arrays and PostgreSQL `unnest`.
- **Date:** 2026-12-11 (amended 2026-12-17, 2026-12-21)
- **Issue:** [#89](https://github.com/danfma/torpor/issues/89) (milestone MVP 2, "Session
  usability"), [#139](https://github.com/danfma/torpor/issues/139),
  [#142](https://github.com/danfma/torpor/issues/142).
- **Depends on:** [#87](https://github.com/danfma/torpor/issues/87) (ADR-0031, `Evict`, `Clear`,
  `Contains`, on `feat/session-evict`: the internal messages of `LazyInitializationException` it
  adds, `LazyInitializationException.cs:32` at `6c0c0f0`) and
  [#88](https://github.com/danfma/torpor/issues/88) (ADR-0032, read-only entities: the
  `ICriteria.SetReadOnly` and `ISQLQuery.SetReadOnly` members this session accepts as no-ops).
  ADR-0032 no longer gives this session a tracker mode: untracked reads come through the rows seam
  of Decision 5. This ADR landed after both (#112, #118).
- **Diagnostics:** TORP0140 to TORP0144 are reserved for this ADR (Decision 9); none is used by
  its first version.
- **Builds on:** ADR-0006 (query runtime, transactions, the statement guard), ADR-0009 and
  ADR-0019 (collections, key-owning collections), ADR-0010 and ADR-0016 (versions, checked rows,
  `xmin`), ADR-0012 (hosting), ADR-0013 (tenancy), ADR-0017 (fetch), ADR-0018 (supplied
  connection), ADR-0020 (pessimistic locks), ADR-0022 (explicit `Reference<T, TId>`), ADR-0023
  (`SessionContext`, `[Sql]`, `EntityRefresh`), ADR-0028 (observability), ADR-0031, ADR-0032.
- **Evidence:** the code at `bbc22b4` (`origin/feat/session-modes-adr`, which is `3f5fe01` on
  `origin/main` plus ADR-0032):
  `src/Torpor/Sessions/{ISession,Session,SessionFactory,SessionBuilder,
  IEntityPersistence,EntityStatements,ISessionTransaction,SessionState,ObjectNotFoundException,
  LazyInitializationException,StaleObjectStateException}.cs`,
  `src/Torpor/Sessions/Tracking/{EntityTracker,EntityEntryTable,EntityOwnership,PendingWrite,
  PendingWriteCursor,WriteKindExtensions}.cs`,
  `src/Torpor/Sessions/Writes/{WriteExecution,WriteExecutionFactory,AutocommitStatement,
  AutocommitOutcome,IWriteTarget,FlushProfile}.cs`,
  `src/Torpor/Sessions/Transactions/{SessionTransaction,ITransactionOwner,IUserTransaction}.cs`,
  `src/Torpor/Sessions/Loading/{AssociationLoaders,ReferenceFetch,ReferenceResolution,
  CollectionFetchOfT,SessionCollectionLoader,ICollectionSource}.cs`,
  `src/Torpor/Sessions/Collections/{PersistentBag,CollectionLoader}.cs`,
  `src/Torpor/Sessions/Queries/{SqlQueryHandler,SqlQuery,SqlEntityQuery,PreparedSqlQuery,
  IQueryOrigin,UnflushedOrigin,EntityQueryRun,IEntityRowsSource,IEntityRows,EntityRows,EntityList,
  UniqueEntity,EntityById}.cs`,
  `src/Torpor/Sessions/Queries/Criteria/{ICriteria,SessionCriteria}.cs`,
  `src/Torpor/Sessions/{EntityModel,TenantAssignment}.cs`,
  `src/Torpor/Sessions/Locking/LockTransactionRule.cs`,
  `src/Torpor/Sql/Syntax/EntityStatementSyntax.cs`,
  `src/Torpor.Hosting/TorporServiceCollectionExtensions.cs`, `src/Torpor/Diagnostics/*`; ADR-0031 as
  committed on `origin/feat/session-evict` (`41aba5a`) and its implementation there (`6c0c0f0`); `docs/specification.md` §8 item 5.
  NHibernate and Hibernate behaviour quoted below is from their documentation and assembly source
  unless it is marked **pinned**: a pinned item was observed on NHibernate 5.7.1 by a
  reference test of slice 1 (`tests/Torpor.Reference.NHibernate/Stateless/`, 39 tests), and the
  text says what was seen. Unpinned NHibernate items noted below as "from the 5.7.1 source" were
  checked in the NHibernate 5.7.1 assembly and XML documentation rather than executed in a test
  (and Hibernate 6's `fetch` note in Question 10 stays unverified and rejected). The phrases quoted
  as "documented" match `NHibernate.IStatelessSession`'s XML documentation ("does not implement
  transactional write-behind or automatic dirty checking, nor do operations cascade to associated
  instances. Collections are ignored by a stateless session... vulnerable to data aliasing
  effects").

## Context

Every Torpor session is a unit of work. A `Get`, a query row or a lazy load appends an entry to the
entity's `EntityEntryTable` with a snapshot captured by the generated `IEntityPersistence.Capture`;
`Add` and `Delete` only mark entries; `Flush` walks every entry, compares it with its snapshot
(`Changes`) and sends the writes it finds, ranked across types (`FlushOrder`) and cascaded through
collections (`CollectionCascadePass`). That is the right shape for a request that loads an
aggregate, changes it and saves it. It is the wrong shape for an import, an ETL step or a nightly
job that reads or writes a hundred thousand rows:

1. **Memory grows with the job.** Every entity read or written stays in the identity map with its
   snapshot until the session is disposed (ADR-0031 adds `Evict` and `Clear` to release them, but
   the job must remember to).
2. **Work grows with the job.** Every flush compares every tracked entity, and under the default
   `FlushMode.Auto` that happens before each query too.
3. **Nothing is immediate.** A write is a pending change until the next flush; to write a row now
   the job flushes, which also compares everything else.

ADR-0032 removes the snapshot and the comparison for reads that will not be written, but keeps the
identity map, because a read-only entity is still part of a unit of work. Specification §8 item 5
asks for NHibernate's other answer, `IStatelessSession`: a session **without a unit of work**. No
identity map, no snapshot, no dirty check, no cascade, no events. `Insert`, `Update` and `Delete`
each run their statement immediately; `Get` and queries return entities the session does not
track, whose lazy associations are not loaded. It leaves three questions for this ADR to answer:

- the API shape (a separate `IStatelessSession` from `SessionFactory`, as in NHibernate);
- whether explicit batching is offered on top of immediate execution;
- how lazy references behave on detached entities.

What Torpor already had when this ADR was first written, with no generated-code change (slice 8
`#142` later amended `IEntityPersistence` with `static virtual` `SupportsUpdateSlices` and
`BindUpdateSlices`):

- **Binding and hydration.** `IEntityPersistence` has every CPU-only piece a stateless write or
  read needs: `ReadId` and `Hydrate`, `Refresh` (every member but the key, from a row), `IdOf`,
  `BindId`, `BindInsert`, `BindUpdate(entity, ColumnSet, VersionWrite, sink)`, `BindVersion`,
  `AdvanceVersion`, `AcceptGeneratedVersion`, `EnsureTenant`, `FillTenant` and `AttachLoaders`.
  `Capture` and `Changes` are the two members a stateless session never calls.
- **Statements.** `EntityStatements` renders `SelectById`, `Insert` and `Delete` when the factory
  is built and an `UPDATE` per set of columns on first use (cached up to 64 sets per entity).
- **Write executions.** `WriteExecutionFactory` picks `AutocommitStatement`,
  `StatementsInTransaction`, `BatchInTransaction` or `AtomicBatch` from the number of writes, the
  transaction and the provider's `WriteBatching` (Npgsql: `Atomic`, a `DbBatch` where the
  connection can create one). Every update and delete checks its affected rows (ADR-0019,
  Decision 6): 0 rows throw `StaleObjectStateException`.
- **Identifiers are application-assigned.** There is no identity-key path; an insert reads back
  nothing but a database-generated version (`xmin`, ADR-0016), through `RETURNING`.
- **References never load** (ADR-0022): a many-to-one field is `null`, `Unloaded(key)` or
  `Loaded(target)`, and reading it never touches a session. Only a collection loads lazily, through
  a `PersistentBag` whose loader belongs to one session; `LazyInitializationException` exists for a
  bag whose session cannot load it.
- **Observation at the connection** (ADR-0028): every statement goes through
  `SessionConnection.BeginStatement`/`EndStatement`, so a second session type that uses a
  `SessionConnection` is logged, traced and measured with no new seam.

## Decision 1: a separate `IStatelessSession`, opened by the factory

**Recommended: a separate public interface with NHibernate's name and verbs, opened by
`SessionFactory` and `SessionBuilder`, sync and async for everything that does I/O.**

```csharp
// SessionFactory: opening sends nothing to the database, as for OpenSession.
public IStatelessSession OpenStatelessSession();
public IStatelessSession OpenStatelessSession(TenantIdentifier tenant);
public IStatelessSession OpenStatelessSession(TenantScope scope);

// SessionBuilder (ADR-0018): the connection, transaction and tenant it holds, unchanged rules.
public IStatelessSession OpenStatelessSession();

namespace Torpor.Sessions;

public interface IStatelessSession : IDisposable, IAsyncDisposable
{
    SessionState State { get; }                                  // never throws
    MultiTenancy.TenantIdentifier? TenantIdentifier { get; }

    TEntity? Get<TEntity, TId>(TId id)
        where TEntity : class where TId : notnull, IEquatable<TId>;
    ValueTask<TEntity?> GetAsync<TEntity, TId>(TId id, CancellationToken cancellationToken = default)
        where TEntity : class where TId : notnull, IEquatable<TId>;
    TEntity? Get<TEntity, TId>(TId id, LockMode lockMode)
        where TEntity : class where TId : notnull, IEquatable<TId>;
    ValueTask<TEntity?> GetAsync<TEntity, TId>(TId id, LockMode lockMode,
        CancellationToken cancellationToken = default)
        where TEntity : class where TId : notnull, IEquatable<TId>;

    void Insert<TEntity>(TEntity entity) where TEntity : class;
    ValueTask InsertAsync<TEntity>(TEntity entity, CancellationToken cancellationToken = default)
        where TEntity : class;
    void Update<TEntity>(TEntity entity) where TEntity : class;
    ValueTask UpdateAsync<TEntity>(TEntity entity, CancellationToken cancellationToken = default)
        where TEntity : class;
    void Delete<TEntity>(TEntity entity) where TEntity : class;
    ValueTask DeleteAsync<TEntity>(TEntity entity, CancellationToken cancellationToken = default)
        where TEntity : class;

    // Decision 4 (amended to IEnumerable<TEntity> in #139)
    void InsertMultiple<TEntity>(IEnumerable<TEntity> entities) where TEntity : class;
    ValueTask InsertMultipleAsync<TEntity>(IEnumerable<TEntity> entities,
        CancellationToken cancellationToken = default) where TEntity : class;
    void UpdateMultiple<TEntity>(IEnumerable<TEntity> entities) where TEntity : class;
    ValueTask UpdateMultipleAsync<TEntity>(IEnumerable<TEntity> entities,
        CancellationToken cancellationToken = default) where TEntity : class;
    void DeleteMultiple<TEntity>(IEnumerable<TEntity> entities) where TEntity : class;
    ValueTask DeleteMultipleAsync<TEntity>(IEnumerable<TEntity> entities,
        CancellationToken cancellationToken = default) where TEntity : class;

    void Refresh<TEntity>(TEntity entity) where TEntity : class;
    ValueTask RefreshAsync<TEntity>(TEntity entity, CancellationToken cancellationToken = default)
        where TEntity : class;
    void Refresh<TEntity>(TEntity entity, LockMode lockMode) where TEntity : class;
    ValueTask RefreshAsync<TEntity>(TEntity entity, LockMode lockMode,
        CancellationToken cancellationToken = default) where TEntity : class;

    ICriteria<TEntity> Query<TEntity>() where TEntity : class;

    ISQLQuery CreateSQLQuery([InterpolatedStringHandlerArgument("")] ref SqlQueryHandler sql);
    [EditorBrowsable(EditorBrowsableState.Never)]
    PreparedSqlQuery PrepareSQLQuery();

    ISessionTransaction BeginTransaction();
    ValueTask<ISessionTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default);
}
```

- **The verbs are NHibernate's** (`Insert`, `Update`, `Delete`, `Get`, `Refresh`), generic like
  `ISession.Add` and `Delete`, so the session finds the entity's persistence without reflection
  (an unmapped type, or a `TId` that is not the mapping's key, throws `InvalidOperationException`
  as `ISession.Get` does). `Insert` returns nothing: NHibernate's returns the identifier
  (**pinned**: the assigned one, boxed), and Torpor's identifiers are assigned by the application.
- **Writes have an async form** because, unlike `ISession.Add` and `Delete`, each one is a round
  trip. The async methods follow `ISession`'s rule: usage errors (a disposed or faulted session,
  a null entity, an unmapped type, a call while a statement of the session reads, and the refusals
  of Decision 2 and their tenant checks: the key-owning child, `Mutable(false)`, nothing to update,
  the `TenantMismatchException` of admission) throw from the call, because the call admits the
  entity before it returns its task; every other failure faults the returned task, including the
  `TenantMismatchException` of the verification at binding (Decision 2); a cancelled token returns a
  cancelled task and sends nothing.
- **`Refresh`** re-reads the entity's row into the instance (NHibernate has `Refresh(object)` and
  `Refresh(object, LockMode)`, from the 5.7.1 source): `SelectById` (or `SelectByIdLocked`) by
  `IdOf(entity)`, then the generated `IEntityPersistence.Refresh`, which overwrites every member
  but the key and keeps a loaded reference's target when the foreign key is unchanged, replacing it
  with the new unloaded key (or clearing it) only when the foreign key changed (matching
  `EntityRefresh.Full`'s contract, ADR-0023 Amendment 2). Collections are not touched. A missing or
  invisible row throws `ObjectNotFoundException` (Decision 9). It is how a job re-reads an instance
  after a `StaleObjectStateException` without a second instance.
- **Reads** are `Get` (with an optional `LockMode`), `Query<TEntity>()` returning the same
  `ICriteria<TEntity>`, and native SQL through the same `CreateSQLQuery` and hidden
  `PrepareSQLQuery` seam, so a decorator forwards both exactly as for `ISession`. The interpolated
  handler added a second public constructor, `SqlQueryHandler(int, int, IStatelessSession)`: the
  compiler passes the receiver of `[InterpolatedStringHandlerArgument("")]` and picks the
  constructor by its type (before slice 3 the only one took `ISession`, `SqlQueryHandler.cs:73`).
  Two internal members had been typed on `ISession` too: `SqlQueryHandler.Complete(ISession)`
  (`SqlQueryHandler.cs:185` before slice 3) and `SqlQuery.IsPreparedBy(ISession)` (`SqlQuery.cs:86`
  before slice 3). Both only compare the preparing session by reference with the consuming one, so
  slice 3 changed both to take the internal `IQueryOrigin` instead, which `Session` and
  `StatelessSession` implement, rather than adding a stateless overload to each.
- **Transactions** are the same `ISessionTransaction`, with the same "one at a time" and
  "refused over a supplied transaction" rules (Decision 3). No `BeginTransaction(IsolationLevel)`,
  which `ISession` does not have either (specification §8 item 6).
- **Not offered:** `Add`, `Flush`/`FlushAsync`, `FlushMode`, `IsDirty`, `Lock`, `Initialize` (all
  three forms), `Evict`, `Clear`, `Contains`, `DefaultReadOnly`, `IsReadOnly`, `SetReadOnly`.
  Each describes a unit of work this session does not have. NHibernate's `Connection`,
  `Transaction`, `IsOpen`, `IsConnected`, `JoinTransaction`, `SetBatchSize`,
  `GetSessionImplementation` and HQL/`QueryOver`/LINQ entry points are not offered either: `State`
  answers the lifecycle, `SessionBuilder` supplies a connection, and Decision 4 replaces
  `SetBatchSize`.
- **Opening** follows `OpenSession` exactly: the same `SessionOpeningPolicy` calls (`OpenWithoutTenant`,
  `OpenForTenant`, `OpenGlobal`), the same exceptions, the connection opened on first use, nothing
  sent at open. `SessionBuilder.OpenStatelessSession()` applies ADR-0018's validation in its order
  (both or neither, no routing, tenant, driver type, open, same connection) and its ownership
  contract: Torpor never opens, commits, rolls back, closes or disposes what it was given.
- **Thread safety and the statement guard** are `ISession`'s: not thread-safe; a call while a
  statement of the session is executing (from a value converter) is refused by
  `OpenReaderGuard` with `InvalidOperationException` (ADR-0006, Decision 11).
- **Implementation shape** (recommended). `IStatelessSession` is public in `Torpor.Sessions`, next
  to `ISession`. Its implementation lives in `Torpor.Sessions.Stateless`: an internal sealed
  `StatelessSession`, built from the same parts as `Session` (`SessionOwnership.Connect`,
  `SessionConnection`, `ImplicitTransaction`, `AutocommitOutcome`, `WriteExecutionFactory`, the
  provider's binder, the factory's `CompiledCatalog` for statements and column maps) and
  implementing the internal query seams (`IQueryOrigin`, `IEntityRowsSource`, `IRowReaderSource`,
  `IUserTransactionSource`, `ITransactionOwner`; the sender of its writes, `StatelessWriteSender`,
  is the `IWriteTarget` of the executions). **It never builds an
  `EntityTracker`.** `EntityTrackers.For` would create the full tracker of a type: its entry table,
  its `OwnerGuards`, and `AssociationLoaders.BindOwners` for a type with collections
  (the tracker's constructor, which binds the owners with `AssociationLoaders.BindOwners`), none of which a stateless session uses. Instead, per entity type and
  on first use, it asks the closed `EntityModel<TEntity, TId, TSnapshot, TPersistence>` (which
  already creates the tracker with the session's ownership, `EntityModel.cs:216-260`) for two
  CPU-only parts: the stateless write source of Decision 4 and the untracked reader of Decision 5.
  Both hold the factory's statements, the session's ownership value and, for the reader, the
  stateless loaders; neither holds an entity between calls. "It holds no per-entity state" means
  exactly that: a bounded set of per-type objects, and nothing that grows with the rows a job reads
  or writes.

**Rejected: a mode of `ISession`** (`factory.OpenSession(SessionMode.Stateless)`, or a flag on the
builder). Half of `ISession`'s members would throw in that mode (`Add`, `Flush`, `IsDirty`,
`Initialize`, `Lock`, `Evict`), the other half would change meaning (`Get` would stop returning
the same instance, `Delete` would write at once instead of at the flush), and nothing in the type
would tell the caller which. Every `ISession` decorator and `SessionContext` (ADR-0023) would have
to handle both meanings.

**Rejected: a base interface shared by `ISession` and `IStatelessSession`** (an `ISessionBase`
with `State`, `Get`, `Query`, `CreateSQLQuery`, `BeginTransaction`). The members look alike and
mean different things: `ISession.Get` returns the tracked instance and tracks the row, the
stateless one returns a new untracked instance every time; `ISession.Delete` marks and the flush
writes, the stateless one writes now and checks the row now; a criteria of one session flushes
before it runs (`FlushMode.Auto`), the other never does. A method that takes the base type cannot
rely on any of it, and a base type invites passing a stateless session where a unit of work was
meant, which compiles and then loses every change made to the instances it returns. NHibernate
keeps the two interfaces unrelated, apart from `IDisposable` (from the 5.7.1 source). The query seam
the two share is internal (`IQueryOrigin`), which is where the sharing belongs.

## Decision 2: writes run at once, with no snapshot and no cascade

Each write is one statement sent before the call returns, through the write executions of
Decision 4 (one write: `AutocommitStatement` outside a transaction, `StatementsInTransaction`
inside one).

**Every write verifies the tenant again when it is bound** (round 2 of the review of slice 4).
`PrepareWrite` starts with `Ensure(entity, TenantAssignment.Verify, TenantOperations.WriteBinding)`,
the call the flush's `EntityTracker.PrepareWrite` makes for every kind of write. Admission verifies
and fills the tenant, but a call that holds the entity lets a converter bound before it, or another
thread, change the entity afterwards: the copy of a multiple call freezes the references, not their
state. Immediately before each entity is bound it must have a tenant equal to the session's, and so
must every loaded target it holds; otherwise the write is refused with `TenantMismatchException`
(operation `write binding`) before its values are bound, so a foreign or unset value present at that
moment is never sent. What is not covered is a change made while that same entity is being bound (a
converter of one of its own columns), as with the flush; the contract says an entity must not be
changed until the call ends. The refusal is a failure of the client while binding, so in an async
form it faults the task, unlike the refusal at admission, and it leaves the session as such a failure
does: before the send when nothing was sent, after it when an earlier statement of the call was (no
batches).

**`Insert(entity)`**

1. The tenant is admitted with `TenantAssignment.AcceptUnset` **only**, then `FillTenant` (ADR-0013,
   Decision 4): an entity of another tenant, or a loaded reference target whose tenant is another
   or **still unset**, throws `TenantMismatchException` before any SQL and is left as it was. This
   differs from `ISession.Add`, which admits with `AcceptUnset | AcceptPendingTargets`
   (`EntityTracker<...>.Add`): `Add` accepts a target that is a new entity not admitted yet
   because the flush's ownership scan verifies it before any SQL. A stateless session has no flush
   and no scan, so nothing would ever verify such a target; refusing it is intended (confirmed by
   the owner on 2026-12-11). A job inserts parents first anyway (the foreign key requires it), and
   `Insert` of a parent fills its tenant, so a child whose reference holds that parent passes; a
   reference that holds only `Unloaded(key)` has no tenant to check.
2. `BindInsert` binds every mapped column in shape order (the generated version excluded, ADR-0016),
   into `EntityStatements.Insert`.
3. A generated version comes back through `RETURNING`, is checked with `VerifyGeneratedVersion`
   before commit (or right after execution in autocommit, faulting the session if conversion fails
   there), and is stored with `AcceptGeneratedVersion` once the statement succeeded. A counter
   version is inserted as the instance holds it (or seed `1` when nullable and `null`), and calls
   `AcceptInsertedVersion` after the statement succeeded, preserving any already non-null value so a
   failed insert leaves a `null` counter `null`.
4. **Collections are ignored**: no member is inserted, no bag is attached (`AttachLoaders` is not
   called, so the instance keeps the list the domain gave it). **References are written, not
   cascaded**: the target's key goes into the foreign key column, whether the field holds
   `Unloaded(key)` or `Loaded(target)`; a target that has no row yet fails at the database
   (foreign key), so a job inserts parents before children itself. There is no flush order.

**`Update(entity)`**

1. There is no snapshot, so it **writes every updatable column**: the shape's columns minus the
   key, the version and the tenant (which `EntityStatementSyntax.Update` refuses). The set is
   computed once per entity type. Its statement is one more lazily rendered member of
   `EntityStatements` (`FullUpdate`), so it neither takes a slot of the 64-set `UPDATE` cache nor
   is rendered on every call once that cache is full. Only `VersionWrite.Checked` is needed:
   `AlreadyWritten` belongs to the owner guards of a flush (ADR-0024), which this session never
   sends.
2. The tenant: an unset tenant is filled and a foreign one refused before any SQL, as
   `ISession.Delete` does for an instance it does not track (ADR-0013, Decision 6); the `UPDATE` is
   qualified by the session's tenant whatever the instance holds.
3. `BindUpdate(entity, fullSet, VersionWrite.Checked, sink)` binds the columns, the key and, for a
   counter version, the next and the current value; the tenant is appended. So the update is
   **checked against the version the instance carries**: a row changed since the instance was read
   affects no row.
4. **0 rows throws `StaleObjectStateException`**, whatever the cause: a changed version, a deleted
   row, a row of another tenant or one hidden by row-level security, and also an update of a row
   that never existed (NHibernate 5.7.1, **pinned**: the same exception, versioned or not, for a row
   deleted after the read and for an instance that never had a row). The instance is left as it was,
   except that an unset tenant was filled before the statement and stays filled (item 2).
5. After the statement succeeded, a generated version returned by `RETURNING` is verified with
   `VerifyGeneratedVersion` (before commit inside a transaction, or right after execution in
   autocommit, faulting the session if conversion fails), and the version is updated in memory
   (`AdvanceVersion` for a counter, `AcceptGeneratedVersion` for a generated version), so the next
   `Update` of the same instance checks the value the row now holds. NHibernate sets the next version
   on the instance before the statement runs (**pinned**: the instance already holds the next version
   when the statement is generated, and after a stale failure it still holds it, 6 against a row at 9,
   having been read at 5), which leaves a failed update's instance one version ahead (Deviation 2). A
   second `Update` of the same instance checks the version the first one wrote (5, then 6, then 7).
6. An entity whose shape has no updatable column and no version (only key and tenant columns)
   cannot be updated: `InvalidOperationException` naming the entity, before any SQL. A versioned
   one sends the version-only update, as ADR-0024's guard does.
7. Collections are ignored; references are written as in `Insert`.
8. An entity mapped `Mutable(false)` (ADR-0032, Decision 7, read from `EntityShape.IsMutable`)
   cannot be updated: `InvalidOperationException` naming the entity, before any SQL, since its
   generated `BindUpdate` throws (confirmed by the owner on 2026-12-11). `Insert` and `Delete` of
   it are allowed (ADR-0032, question 3, decided by the owner on 2026-12-11).

**`Delete(entity)`**

1. The tenant is filled or verified as in `Update`.
2. `BindId(IdOf(entity))`, then `BindVersion` for a versioned entity, then the tenant, into
   `EntityStatements.Delete`. No row is read first.
3. **0 rows throws `StaleObjectStateException`**, versioned or not (ADR-0019, Decision 6). NHibernate
   5.7.1 is **pinned** to differ for an unversioned delete: it throws the base class
   `StaleStateException` ("Unexpected row count: 0; expected: 1"), and `StaleObjectStateException`
   (a subclass of it) only for a versioned one, and for an update of either kind. Torpor has no
   `StaleStateException` and throws its one `StaleObjectStateException` in every case, as ADR-0019
   decided for the flush; a port that catches NHibernate's base class catches the Torpor type
   instead. The decision stands (Deviation 4).
4. **No cascade of any kind.** Children are neither loaded nor deleted, orphans are not looked for.
   A parent whose children still reference it fails at the database (the foreign key), unless the
   schema itself cascades (`ON DELETE CASCADE`), which is the database's business.

**Key-owning collections (ADR-0019).** The child of a collection that owns its key column carries
no member for that column: the key is appended to its `INSERT` from the owner's link
(`EntityTracker.BindOwnerKey`, `OwnerLinks.TryBind`), which only a unit of work holds. A stateless
session cannot know it, so **`Insert` of such a child is refused** with `InvalidOperationException`
naming the child and the owner's collection, before any SQL. Inserting the row with a `NULL` key
(what NHibernate's stateless session does with it, **pinned**: it inserts the row with no key
column, so the key is `NULL`, and raises nothing) would
either fail on a `NOT NULL` column or write an orphan that no owner loads. `Update` and `Delete` of
such a child are allowed: neither writes the owner key column (`EntityStatementSyntax.Update` sets
mapped columns only; the delete is by the child's key). An overload that names the owner,
`Insert(child, owner, association)`, would make the insert possible; it is not offered (question 5,
decided).

**Rejected: an `Update` of the changed columns only**, from a snapshot the stateless session would
capture at `Get`. It is exactly the state this session exists not to keep, and an instance the job
built itself (the common ETL case) has no snapshot anyway. Writing every column is what NHibernate
does (from the 5.7.1 source: `StatelessSessionImpl.Update` passes `null` for `dirtyFields`) and
what specification §8 item 5 states.

**Rejected: cascading inserts and deletes along `Cascade.All`.** A cascade needs to know which
members are new and which rows exist, which is the unit of work's knowledge. NHibernate's stateless
session does not cascade (documented: "operations ... do not cascade to associated instances").

## Decision 3: transactions and failures

**Without an explicit transaction, each write commits on its own.** One write is one autocommit
statement (`AutocommitStatement`); a multiple call of Decision 4 is all-or-nothing on its own (an
atomic batch, or the implicit transaction that `WriteExecutionFactory` picks). Reads run in
autocommit, as `ISession`'s do outside a transaction; there is no staging, because nothing is
published to an identity map.

**Inside a transaction** (`BeginTransaction`, or the application's supplied one), every statement
joins it. `Commit` flushes nothing (there is nothing pending); the transaction's `ITransactionOwner`
callback before commit is empty.

**Failures, and what they leave:**

| Failure | Outside a transaction | Inside the session's transaction | Inside a supplied transaction |
| --- | --- | --- | --- |
| A usage error (unmapped type, guard, null argument, a refusal of Decision 2); a disposed session is `Closed` and throws `ObjectDisposedException` | session `Open` | `Open`, transaction committable | `Open` |
| A client-side failure before the statement is sent (binding, a converter) | `Open`, nothing sent | `Open`, transaction committable | `Open` |
| The server rejected the statement and the connection is open (`IFailureClassifier`), a write | `Open`: nothing applied, the instance unchanged | transaction rollback-only | session `Faulted` (ADR-0018, Decision 5) |
| `StaleObjectStateException` (0 rows) | `Open`, instance unchanged | transaction rollback-only | session `Faulted` |
| A write whose outcome is unknown (lost connection, client timeout or cancellation after sending, a classifier that throws, or a provider that reports no row count for a checked write), or that applied and returned no generated version (ADR-0016) | session `Faulted` | transaction rollback-only | session `Faulted` |
| A generated-version converter throws after execution (`VerifyGeneratedVersion`, ADR-0030) | session `Faulted`, the cause wrapped in an `InvalidOperationException` (`AutocommitOutcome.FailAppliedVersion`; `OutOfMemoryException` unwrapped) | transaction rollback-only, the converter's own exception | session `Faulted`, the converter's own exception |
| Accepting written versions fails after the write succeeded (`AcceptInsertedVersion`, `AdvanceVersion` or `AcceptGeneratedVersion`); the exception is an `InvalidOperationException` wrapping the cause, saying whether the write is committed or inside the active transaction (`AcceptanceFailure`, one factory per session: `ISession`'s message says to discard it; the stateless one says so only when committed, and inside a transaction says to roll back and read the entity again; `OutOfMemoryException` unwrapped) | session `Faulted` | transaction rollback-only, session `Open`: nothing is tracked, so the rollback undoes the write and the instance is the job's to re-read | session `Faulted` |
| A failed driver call of a read | `Open` | transaction rollback-only | session `Faulted` |
| A failed commit (unknown outcome) or a failed rollback, also of the implicit transaction of a multiple call | session `Faulted` | session `Faulted` | not applicable |
| An explicit rollback, or disposing the transaction without a commit | not applicable | **session `Open`** | not applicable |

- **A multiple call (Decision 4) counts as one write** for this table, with one refinement: sent
  statement by statement (`StatementsInTransaction`, a provider without batches), a failure of any
  kind after its first statement was sent counts as a failure inside the transaction, because the
  earlier statements applied. A batch is prepared whole before it is sent, so a client-side failure
  while it is prepared has sent nothing.
- **The difference from `ISession` is the first column and the last row.** A failed autocommit
  write of `ISession` leaves its change pending, so it can be retried by the next flush, which is
  why an unknown outcome discards it. A stateless session keeps nothing pending: a write the server
  rejected is simply not applied, and the session stays `Open`. A rollback discards an `ISession`
  because its snapshots describe writes the database no longer holds; a stateless session has no
  snapshot, so it stays `Open`.
- **NHibernate's stateless session stays usable after a rollback** (**pinned** on 5.7.1: after
  `Rollback()` the same session inserts, reads and begins another transaction, and the rolled-back
  row is absent), which is what the last row of the table says of Torpor's. It also stays usable
  after a statement the server rejected inside a transaction, but PostgreSQL then refuses every later
  statement of that transaction (`25P02`), and NHibernate's `Commit()` of it does not throw
  (**pinned**). Torpor's transaction is rollback-only and its `Commit()` throws
  (Deviation 13).
- **Which failures happened before the send** is known through `IWriteTarget.BeforeSend` (Decision 4,
  item 5): a failure inside the session's transaction that precedes the signal leaves it
  committable, one that follows makes it rollback-only.
- **Why an unknown outcome still faults it.** The exception alone does not say whether the row was
  written, and the instance was not updated (its counter version was not advanced, no `xmin` was
  stored), so the next `Update` of it would fail stale or, for an unversioned entity, apply a
  second time. `Faulted` is Torpor's one signal that the database may not hold what the application
  believes; the job must re-read before it goes on. After a failed commit or rollback the server
  transaction may still be open on the connection, so the connection is not reused either.
- **What a rollback does not undo.** Instances written inside a transaction that rolls back keep
  what the session did to them: an advanced counter version, a stored `xmin`, a filled tenant. The
  rows do not. A job that rolls back and retries re-reads its instances (`Get` or `Refresh`)
  first. The guide says so where it introduces transactions of a stateless session.
- **What a failed write leaves on the instance.** The version is not advanced and no generated version
  is stored, since both wait for the statement to succeed. An unset tenant is the one exception: it is
  filled before any SQL, as `ISession.Delete` fills it, and stays filled when the write fails or is
  refused later. A refusal of a foreign tenant at admission happens before the fill and changes
  nothing; a refusal at binding (Decision 2) comes after it, so the tenants filled at admission stay
  filled, on the entities of the call that were not yet bound too.
- **One rule for rollback-only.** Every failure inside the session's own transaction makes it
  rollback-only, a `StaleObjectStateException` included, as for `ISession`'s flush, `Lock` and
  locked reads (`LockTransactionRule.FailTransaction`). A stale single write has applied nothing
  and PostgreSQL has not aborted the transaction, so leaving it committable is defensible; it is
  not recommended, because a multiple call's stale write comes after writes that did apply, and two
  rules for one exception are a trap.
- **Implementation:** `ITransactionOwner.TransactionEnded(transaction, committed)` could not tell
  an explicit rollback from a failed commit or rollback (both reported `committed: false` in
  `SessionTransaction.End`); it gained a three-valued outcome (committed, rolled back, unknown), and
  `Session` still discards on the last two.

## Decision 4: batching, explicit and immediate

**Recommended: single writes are immediate, and three explicit calls send many rows of one type at
once: `InsertMultiple`, `UpdateMultiple` and `DeleteMultiple`** (and their async forms), each taking
an `IEnumerable<TEntity>` (changed from `IReadOnlyCollection<TEntity>` on 2026-12-17 in `#140`, so
collections declared as `IList<TEntity>` such as `parent.Children` and lazy sequences compile
directly). Each is still immediate: the statements are sent before the call returns, and nothing is
pending afterwards.

- **Naming (`#139`, 2026-12-17).** The `…Multiple` names stay (Hibernate ORM 7). `…All` was
  rejected (`DeleteAll` reads as "delete the table", and `All` is a LINQ predicate in C#); `…Range`
  was considered and not taken.

- **What is sent.** Every element is prepared exactly as its single write (Decision 2), in the
  collection's order, and the statements go through the execution `WriteExecutionFactory` picks
  for that many writes:

  | Call | Outside a transaction | Inside a transaction |
  | --- | --- | --- |
  | one element | `AutocommitStatement` | `StatementsInTransaction` |
  | `InsertMultiple`, two or more | `AtomicBatch` (Npgsql), or the implicit transaction | `BatchInTransaction` |
  | `UpdateMultiple`, `DeleteMultiple`, two or more | `BatchInTransaction` in the implicit transaction (for `UpdateMultiple`, one `UPDATE ... FROM unnest(...)` command when eligible, see below): a checked write's 0 rows must undo the others (`FlushProfile.HasCheckedWrite`) | `BatchInTransaction` (or one `unnest` command for `UpdateMultiple`) |
  | any, provider without batches (`WriteBatching.None` or `CanCreateBatch == false`) | `StatementsInTransaction` in the implicit transaction | `StatementsInTransaction` |

- **All or nothing outside a transaction**, in memory too: counter versions call
  `AcceptInsertedVersion` after `InsertMultiple` succeeds and `AdvanceVersion` after
  `UpdateMultiple` succeeds, and generated ones call `VerifyGeneratedVersion` before commit (or fault
  after an atomic autocommit failure) and `AcceptGeneratedVersion` only after the whole call
  succeeded, as a flush accepts its writes. A failure leaves every instance as it was, but for an unset tenant
  filled before the send; the outcome rules of Decision 3 apply to the call as a whole.
- **One batch per call.** The flush sends all its writes in one `DbBatch` today (`WriteExecution.Fill`
  has no chunk size), and Npgsql takes thousands of statements in one batch. A chunk size (a
  parameter, or Hibernate's JDBC batch size) is not offered (question 2, decided); chunks would
  need the implicit transaction outside a user's transaction to stay all-or-nothing.
- **Single-statement `UpdateMultiple` via column arrays (amended 2026-12-21, `#142`).** When
  `UpdateMultiple` has two or more rows, `WriteExecutionFactory.BatchesEnabled` is `true`
  (`WriteBatching != WriteBatching.None` and `CanCreateBatch` is `true`; otherwise it uses
  `StatementsInTransaction`), the dialect implements `IColumnArrayUpdateDialect` (PostgreSQL),
  `EntityStatements.SupportsColumnArrayUpdate` is `true` (complete `ColumnDefinitions` matching
  `EntityShape.ColumnCount`), the binder implements `IColumnArrayBinder` (`NpgsqlParameterBinder`),
  `TPersistence.SupportsUpdateSlices` is `true`, and the data source has not been disabled
  (`EntityStatements.IsColumnArrayUpdateDisabledFor`), `StatelessWriteSender` delegates to
  `ColumnArrayUpdateExecution`. On PostgreSQL it executes one
  `UPDATE ... AS "t" SET ... FROM unnest($1, ..., $k) WITH ORDINALITY AS "v"(..., "ord") WHERE ...`
  `RETURNING "v"."ord"[, "t"."<version>"]` command inside the transaction (explicit or implicit).
  Column arrays are rented from `ArrayPool<T>.Shared` as `ArraySegment<T>` slices via
  `ColumnSliceRentals` and `ColumnSliceLease` (`[EditorBrowsable(EditorBrowsableState.Never)]`,
  single-owner, non-copyable, disposed idempotently on the same variable; returning every remaining
  slice and the `slots` array if a returner throws and rethrowing a single failure via
  `ExceptionDispatchInfo` or multiple via `AggregateException`; clearing the populated
  prefix when `RuntimeHelpers.IsReferenceOrContainsReferences<T>()`). Text-backed database types
  (`jsonb`, native enums) are cast explicitly in both `SET` and key predicates in `WHERE`; tenant
  ownership binds as a trailing scalar parameter outside `unnest(...)`. `NpgsqlParameterBinder`
  throws `ArgumentNullException` for null parameters or backing arrays, `ArgumentException` for
  non-`NpgsqlParameterCollection` collections or `Nullable<T>` in `AddSlice`, and
  `NotSupportedException` for `byte`/`sbyte` in `AddSlice`/`AddNullableValueSlice`;
  `ColumnArrayUpdateStatement.Accept` throws `NotSupportedException` for dialects without
  `IColumnArrayUpdateDialect`. Returning
  `"v"."ord"` matches rows by input position regardless of server return order: out-of-range
  ordinals and duplicate ordinals on version-returning updates (when the version column is present)
  fail immediately with `InvalidOperationException` (`FailStatement` without draining).
  Otherwise all remaining rows are drained before `EndStatement(matchedCount)` (deduplicating
  distinct ordinals when ordinals are present—for non-version-returning updates or
  version-returning updates with `FieldCount == 1`—or counting rows for version-returning
  updates when `FieldCount == 0`; a non-version-returning update with `FieldCount == 0` fails on
  `GetInt64(0)` via `FailStatement`). If
  `missingVersion` occurred with zero ordinals (`!hasAnyIndex`), `NoReturnedVersionException` is
  thrown with the received row count instead of blaming row `0`; otherwise stale or duplicate-key
  gaps (`matchedCount < count`) throw `StaleObjectStateException` before missing version columns
  throw `NoReturnedVersionException` with `matchedCount` (the distinct ordinal count when ordinals
  are present, or the received row count when none are). Returned generated versions are
  read strictly as `uint` (`GetFieldValue<uint>(1)`) into a pooled `uint[]` buffer and verified via
  `VerifyGeneratedVersion` only after both checks (still before commit). Entities whose
  updatable, key, or version columns
  have provider type `byte`, `byte?`, `sbyte`, `sbyte?`, or an array/collection type (other than
  `byte[]`, while `string` and `jsonb`/enum-converted columns remain eligible) stay on
  `BatchInTransaction` when `BatchesEnabled` is `true` (otherwise `StatementsInTransaction`). If
  `ExecuteReader` or `ExecuteReaderAsync` throws `InvalidCastException` or
  `NotSupportedException` before returning a reader (for example, `NpgsqlSlimDataSourceBuilder`
  without `EnableArrays()`), `IWriteTarget.BeforeSend()` is intentionally withheld (caveat: a
  custom `DbCommand` wrapper throwing either exception post-send would trigger re-execution),
  `CancelUnsentStatement()` / `SessionObservation.Cancel()` unwinds the unsent observation
  (subtracting `_countedFlushStatements` from `_flushStatements` (clamped at 0) and resetting
  `_countedFlushStatements` to 0 even when only metrics listen, and stopping any active
  span with `ActivityStatusCode.Unset` and no error log), `DisableColumnArrayUpdateFor` memoizes the
  fallback per entity and per `DbDataSource` instance, and the call retries immediately through
  `BatchInTransaction`.
- **An empty sequence** of an allowed entity type does nothing and opens no connection; entering
  the statement guard and entity-type refusals (such as `InsertMultiple` of a key-owning child or
  `UpdateMultiple` of a `Mutable(false)` entity) run before `GetEnumerator()` and throw even when the
  sequence is empty (changed in `#140` from slice 4's pre-admission `Count == 0` return, so an empty
  call made while another statement of the session is executing throws without enumerating; when
  `Count == 0` on a counted collection, `HoldCounted` still checks one `MoveNext()` so a
  misreporting collection throws). A `null` element throws
  `ArgumentException` before anything is prepared. The same instance twice is not detected: two
  inserts fail on the key, two updates of a versioned entity fail stale, and the call is undone.
- **One type per call.** A mixed import calls `InsertMultiple` once per type, parents first.
- **Observed as one statement** (ADR-0028): a batch is one `torpor.statement` activity with
  `db.operation.batch.size` and one log event per statement of the batch; a column-array
  `UpdateMultiple` is one `torpor.statement` activity without `db.operation.batch.size`.

**The write executions needed a seam (a refactor, no behaviour change; built in slice 1).** They
were typed on the flush: `WriteExecution.Execute` took a `PendingWriteCursor`, and a `PendingWrite`
named an `EntityTracker` and an entry index. What the executions called on a write was four members,
always through that tracker (`PrepareWrite`, `ReturnsVersion`, `VerifyAffected`,
`VerifyReturnedVersion`). The tracker's `PrepareWrite` reads the entity from its entry table by the
write's index, and its stale check and returned-version store are indexed by entry, so a stateless
write could not go through a tracker without first being given an entry, which is the unit of work
this session does not have. Slice 1 built:

1. **A binding-and-statements component with no unit of work**, `EntityWriter<TEntity, TId,
   TSnapshot, TPersistence, TOwnership>`: a `readonly struct` holding the factory's
   `EntityStatements` and the session's ownership value. It holds no version facts: it reads them
   from `TPersistence.Shape`, which it is closed over. It binds an entity it is handed, into a sink
   its caller passes (so the tracker can still wrap it in a `SharedOwnerKeyCheck` and append the
   owner key after it), and returns the statement: an insert (`BindInsert`, mapped columns only), an
   update of a column set (`BindUpdate` with a `VersionWrite`), an update of every updatable column
   through `EntityStatements.FullUpdate` (Decision 2: outside the 64-set cache), a delete (`BindId`,
   `BindVersion`), each followed by the tenant (`_ownership.Bind`). It verifies ownership with the
   assignment its caller passes and fills the tenant (`Fill`). It decides whether a checked write found
   no row (`FoundNoRow`: the one place of the `ChecksRows` rule and of the provider's duty to report a
   row count) and builds the stale and missing-version exceptions from an identifier, not an index;
   the caller reads the identifier only for the write that failed. **Both write sources compose it.**
   The tracker keeps what is unit-of-work knowledge around it: finding the entity by entry, the owner
   key of a key-owning child (`BindOwnerKey`, `OwnerLinks`), the owner guards' `VersionWriteOf`, the
   tracked identifier of a delete, and the returned versions kept until `AcceptWrites`. The stateless
   source adds its own knowledge: the elements of the current call and their returned versions.
2. **An internal abstract `WriteSource`** in `Torpor.Sessions.Writes`, declaring the four members the
   executions call, all abstract: a source says itself that it checks nothing or returns no version.
   `EntityTracker` derives from it (it derived from nothing but its interfaces before), and its
   defaults for those three members belong to the tracker, not to the contract. So does
   `StatelessWrites<TEntity, TId, TSnapshot, TPersistence, TOwnership>`, the stateless source, one per
   entity type per stateless session, created from the `EntityModel` (Decision 1) in slice 2.
   `PendingWrite.Tracker` became `PendingWrite.Source`, typed `WriteSource`. `PendingWrite`,
   `WriteKind` and `WriteKindExtensions` moved to `Torpor.Sessions.Writes` with it, so `Tracking`
   depends on `Writes` and not the reverse.
3. **What a `PendingWrite` means for each source:**

   | Field | Flush (`EntityTracker`) | Stateless call (`StatelessWrites`) |
   | --- | --- | --- |
   | `Source` | the entity type's tracker | the entity type's stateless source |
   | `Index` | the entry's index in the tracker's `EntityEntryTable`, valid for the flush (ADR-0031 compacts only outside a flush) | the element's position in the call's elements: 0 for a single write, 0 to n-1 in the collection's order for a multiple call |
   | `Kind` | `Insert`, `VersionOnly`, `Update` or `Delete`, from the entry | the call's: `Insert`, `Update` or `Delete`, the same for every element |
   | `Changes` | the columns `Changes` found | the type's full updatable set (Decision 2) for `Update`, `default` otherwise |

   The call's elements are held by the source only while the call runs: a single write holds the
   entity in a field, with no allocation; a multiple call enumerates the `IEnumerable<TEntity>`
   **exactly once**, when it is admitted, **lists included** (read through the enumerator and never by
   index). When the source implements `ICollection<TEntity>` or `IReadOnlyCollection<TEntity>`, it
   reads `Count` (refusing negative counts or enumerations whose length differs from `Count`), rents
   one `TEntity[]` of that size from the shared pool, and copies once with no extra allocation over
   that rent (or returns immediately before renting if `Count == 0`, after checking the entity type).
   When it implements neither, it enumerates once into pooled memory: an empty sequence of an
   allowed entity type rents nothing and opens no connection, a single-element sequence uses the
   source's single-entity slot with no array rent, and two or more elements rent and grow via
   `ArrayPool<TEntity>.Shared` (returning and clearing superseded buffers
   before propagating any error). Every later step (verify, fill, bind, read the identifier,
   accept) reads that copy. A list read in place cannot guarantee that what was verified is what is
   written: its indexer may build another instance on every read (a lazy projection), and an element
   replaced while the statements are bound or after they were sent would be written, or would have
   its version advanced, with no tenant check ever having seen it. That is a tenant-isolation hole
   the caller did nothing wrong to open. The cost is one reference per row, in pooled memory, and in
   exchange the call needs no rule about what the caller may do to its collection. The returned
   versions of a call go into a rented `uint` array indexed like the elements, are verified during
   execution with `VerifyGeneratedVersion`, and are applied (`AcceptInsertedVersion` on counter
   inserts, `AdvanceVersion` on counter updates, and `AcceptGeneratedVersion` on generated versions)
   only after the whole call succeeded. When the call ends, successful or not, the source returns what
   it rented and drops its references.
4. **The cursor is a struct type parameter**, `TWrites : struct, IPendingWrites`, so the flush stays
   allocation-free and a stateless call supplies `StatelessWriteCursor`, which walks its source's
   elements (slice 2). `IPendingWrites` holds what an execution calls, `Next`, which advances to the
   next write: a source with state about its pending writes marks the one it returns as being written
   (the flush's trackers do), and a source with none only moves on. `HasNext` and `HasCheckedWrite`,
   which `Session.ProfileOf` reads to profile a flush, stay on `PendingWriteCursor`.
5. **The signal that a statement was sent.** Decision 3's table separates a client failure before
   the statement is sent (the session stays `Open`, and a transaction can commit) from a failure
   after (rollback-only). Autocommit knows which (`AutocommitOutcome.Settle(failure, sent)`), but
   `StatementsInTransaction` and `BatchInTransaction` only let the exception through, and
   `Session` marks its transaction rollback-only whatever the failure was (`FailFlush`). So
   `IWriteTarget` has one more member, `BeforeSend()`, that every execution calls once per command or
   batch, after the write is bound and the connection is open and right before the command or batch
   is handed to the driver. `Session` ignores it, so a flush settles a failure exactly as it does without it;
   the stateless session records it, and a failure that follows it is a failure after the
   send. A cancellation after the signal counts as after the send. `BeforeSendSignalTests` pins, for
   each of the four executions, sync and async, that the signal follows the binding of every write
   of the command or batch and precedes the driver call.

*The cursor type is a parameter of the class, `WriteExecution<TWrites>`, not of `Execute`.* A type
parameter on the abstract `Execute` and `ExecuteAsync` would make them generic virtual methods, which
Native AOT dispatches through a runtime lookup rather than a vtable slot. The class-level shape was
chosen for simplicity and to keep generic virtual dispatch out of Native AOT, **without a
measurement**. PR #73's +23.7% is no evidence for it: that was the cascade's `ICollectionVisitor` on
a clean flush of 1000 owners, and `Execute` runs once per flush, which a clean flush never reaches.
Question 13 had made the class-level shape the fallback "if slice 1 measures the generic virtual
call"; slice 1 measured nothing, so building it is a **deviation from that answer**, reported to the
owner on 2026-12-16. No generic virtual `Execute` was built, so nothing compares the two shapes. The
read path declares one generic virtual, `EntityTracker<TEntity>.Materialize<TColumns>`, which the
write path does not take on.

So the parameter sits on the class: `WriteExecution<TWrites>` and its four executions
(`AutocommitStatement<TWrites>`, `StatementsInTransaction<TWrites>`, `BatchInTransaction<TWrites>`,
`AtomicBatch<TWrites>`), each with one pair of singletons per cursor type, ordinary virtual calls,
and the cursor a constrained call on a struct. `PendingWriteCursor` is the only cursor until the
stateless one of slice 2. `WriteExecutionFactory` stays one object per provider and picks the
singleton of the closed class in `For<TWrites>(FlushProfile)` from the profile and an enum of how
several writes are sent (`SeveralWrites`: the switch names every value and throws on an unknown one),
so the provider's batching is probed once whatever the cursor types. The price is a second set of
singletons per cursor type.

*Where slice 1 put the rest.* `EntityWriter<...>` lives in `Torpor.Sessions.Tracking` next to the
tracker. The tracker does not keep the writer in a field: it builds it where it writes
(`PrepareWrite`, `VerifyAffected`, `StaleAt`, `ReturnsVersion`, `VerifyReturnedVersion`) from the
`EntityStatements` and the ownership it already holds, because a struct field pads the tracker by 8
bytes and the allocation tests pin its size. The stateless source, which has no such pin, holds its
writer in a field. The cursor's `NextWrite` and `HasWrite` stay on `EntityTracker`.

*Built in slice 2.* `IStatelessSession` is public in `Torpor.Sessions`; `StatelessSession`,
`StatelessWriteSources` (one write source per entity type, created on first use), `StatelessWrites`
(a non-generic base, a base per entity, and the class closed over the persistence and the ownership)
and `StatelessWriteCursor` are in `Torpor.Sessions.Stateless`. The closed source holds an
`EntityWriter` and nothing of the statements but the owner-key edge and the updatable columns; it
holds the entity of a call only while the call runs (`Release` runs after every call, `Accept` is the
one place a version is advanced or accepted, only after the statement succeeded, and `IsIdle` is the
test-only proof that nothing is held). The tenant-ownership choice that the tracker's creation and the
source's creation share lives in one `EntityModel.CreateOwned`. `ITransactionOwner.TransactionEnded`
takes a `TransactionOutcome` (committed, rolled back, unknown): the stateless session discards itself
only on the last. The failure table is settled in `StatelessWriteSender.Fail` (`StatelessSession.Fail` until slice 4): a failure is "before send"
until the executions call `IWriteTarget.BeforeSend`, which the sender clears at the start of every
call, so inside a transaction a failure of binding leaves the transaction committable and a supplied
session open, while any later failure makes it rollback-only or faults the supplied session; outside a
transaction `AutocommitOutcome` settles it. The two members of the persistence that ADR-0030 added
are called in one place each: `StatelessWrites.VerifyReturnedVersion` calls `VerifyGeneratedVersion`
before it keeps the returned version, and `StatelessWrites.AcceptInserted` calls
`AcceptInsertedVersion`, which gives a null counter its seed. A failure while accepting is wrapped by
`StatelessWriteSender.Accept` (`StatelessSession.Accept` until slice 4) in the exception `Session.AcceptWrites` raises (`AcceptanceFailure`).
`EntityWriter.NoReturnedVersion` creates `NoReturnedVersionException`, so an absent version is not
reported as a converter failure. The single-write cursor yields no write after the first; the multiple calls (slice 4) extend
the same source to several elements, and change `Write`, `SendAsync` and `Fail` with it: a call that
begins the implicit transaction commits it before `Accept` and rolls it back when the call fails.
For that slice, `StatelessWrites.OutcomeUnknown` (a provider that reported no row count) does not
count when the implicit transaction undid the call, because a rollback leaves nothing applied; and
`applied = true` is set only after the implicit transaction's commit, not after the statements.

*Built in slice 4.* `InsertMultiple`, `UpdateMultiple`, `DeleteMultiple` and their async forms are on
`IStatelessSession` and on `StatelessSession`, which sends them through the one write source, cursor and
executions of a single write: the source has a second admission, `BeginMany`, and the profile's `Several`
is `Count > 1`, so a call of one element is the single write of the table. Where slice 4 decided what
the text above left open:

- **The implicit transaction is the sender's to end.** `StatelessWriteSender.Send` and `SendAsync` run the executions;
  a call that began an implicit transaction (`ImplicitTransaction.IsActive`, a new read-only member)
  commits it, and only then counts as applied and accepts. A call with no
  transaction of its own (an atomic batch, a single statement, the user's transaction) counts as
  applied as soon as the executions returned. On a failure the sender reads `IsActive`, rolls back
  with `TryRollback`, and `Fail(source, applied, begun)` settles it (`begun`: the call had begun a transaction of its own
  when it failed, which the rollback ended): a call whose rollback succeeded
  left nothing applied, so `OutcomeUnknown` (no row count) does not count; a failed rollback or commit
  already discarded the session. An insert in an atomic batch has nothing to undo, so it keeps the
  rules of a single write.
- **One type sends the writes** (round 1 of the review). `StatelessSession` would pass 800 lines once
  the reads join, so the sending moved to `StatelessWriteSender` (`Torpor.Sessions.Stateless`), the
  `IWriteTarget` of the executions: the statement guard (`Admit` enters it, `Send` and `SendAsync` give it
  back), the sent flag, the implicit transaction, the autocommit settlement, the write executions, the
  profile and `Fail`. The session keeps the facade and the lifecycle, and the sender asks it only for
  the user's transaction as it stands, through `IUserTransactionSource` (the interface `Session` and the
  queries already use): whether one is current, and `IUserTransaction.FailedInside()` on it. Cost: one object per session (about 72 bytes) that holds the references the session no longer
  holds, so a net of about 32 bytes; nothing per call, since the cursor is still a struct. A single write
  and a multiple one now take the guard first and admit second; the single write used to admit first, and
  a refusal of the admission gives the guard back.
- **Admission is two passes.** `Refuse(kind)` raises what the type refuses (a key-owning child,
  `Mutable(false)`, nothing to update) before the collection is read. Then every element is verified
  (a null element is an `ArgumentException` naming its position, with the parameter `entities`; a
  foreign tenant or a loaded target of another or unset tenant is a `TenantMismatchException`) and only
  then every unset tenant is filled, so a refusal anywhere sends nothing and fills nothing. An empty
  collection returns after the usage checks of every call (disposed or faulted session, null
  collection, unmapped type, a statement executing) and before the connection or the guard are touched.
  The statement guard is entered before the collection is read and kept by the call, because the
  enumerator of a collection is user code: a call into the session from it is refused, so it cannot
  start another call on the source being filled.
- **Elements** live in `StatelessCallElements<TEntity>`, a mutable struct field of the source: one
  entity in a field (a single write), or the references of the caller's collection copied once, at
  admission, into an array rented from the shared pool, whatever the collection is: a list too, which
  is enumerated and never read by index (round 1 of the review of slice 4; the first draft read a list
  in place). The call then works only on the copy. A count that is negative, or does not match what the
  enumeration gives (more or fewer elements), is an `InvalidOperationException` raised before anything
  is sent; an enumerator that throws gives the array back, cleared, and its exception goes through the
  call. The returned versions of a call of several go into a `uint[]` rented on the first one and
  indexed like the elements; a call of one keeps its field. `Release`, in the `finally` of every call,
  returns both arrays cleared, after success, failure and cancellation; `IsIdle` is the test of it, and
  a test on a dedicated thread seeds the pool's per-thread cache to prove the very array the call
  rented is back and empty.
- **A collection that changes while the call runs** has no effect on the call. Round 1 replaced the
  rule of the first draft (a list read in place, its `Count` compared on every read, "must not change"):
  it detected an element added or removed and not one replaced, and a lazy projection or a replaced
  element made the call write an instance other than the one it verified. With the copy there is no
  rule left to break: elements added, removed or replaced after the call began are not seen, the rows
  written and the versions accepted are those of the copy, and a change cannot leave an atomic batch
  applied with nothing accepted. The instance twice in one call is still not detected (see above).
- **What a failure of `Accept` leaves.** The versions are accepted one element at a time after the commit;
  a converter that throws for the third leaves the first two advanced, and the session is discarded
  (the rows are committed and the instances cannot be trusted), like a single write that applied and
  could not be accepted.
- **Observed as one statement.** A batch is one `torpor.statement` activity with
  `db.operation.batch.size` and one log event per statement of the batch; a call sent statement by
  statement is one activity each; and a column-array `UpdateMultiple` dispatched by
  `StatelessWriteSender` to `ColumnArrayUpdateExecution` is one `UPDATE` `torpor.statement` activity
  without `db.operation.batch.size`, reporting matched rows via `EndStatement(matchedCount)` before
  post-read stale checks, missing-version checks, and returned-version converters (local driver
  rejection before send calls `SessionObservation.Cancel()`, leaving an `ActivityStatusCode.Unset`
  span with no error log). `StatelessMultipleWriteTests` pins the absence of flush activities;
  `StatelessUnnestUpdateTests` pins the fallback activity sequence (`"UPDATE"`, `"BATCH UPDATE"`,
  `"BATCH UPDATE"`), zero `ActivityStatusCode.Error` statuses, and zero error log events.
- **#123 (ADR-0030).** `VerifyGeneratedVersion` has its one place in `VerifyReturnedVersion`, called for
  the version each element's statement returned while the statements run, and `AcceptInsertedVersion`
  in `AcceptInserted`, called per element after the commit. Every returned version is therefore verified
  before any entity is changed: a converter that rejects the version of an element in the middle undoes
  the call (outside a transaction, when it began its own) and leaves every instance as it was, and a
  null counter seeded by `InsertMultiple` is not stale for the `UpdateMultiple` that follows it, in the
  same session or in another (pinned by `StatelessConvertedVersionMultipleTests`).

*Built in slice 6.* The PostgreSQL scenarios of the writes (`StatelessConvertedVersionScenarios`,
`StatelessTenantScenarios`, `StatelessTransactionScenarios`, beside the two of slices 2 and 4) and
the reads (`StatelessReadScenarios`, `StatelessReadLockScenarios`, `StatelessTenantReadScenarios`),
the allocation tests (`StatelessAllocationTests`: `InsertMultipleAllocatesNoEntry`,
`SingleInsertIsFlat`, the returned-version pin, and `ListAllocatesNoEntryPerRow` in
`StatelessAllocationTests.Reads.cs`), the benchmarks (`StatelessInsertBenchmarks`,
`StatelessUpdateBenchmarks`, `StatelessUpdateLoadedBenchmarks`, and `StatelessListBenchmarks`
reusing `TorporOrderListings` shared with `ReadOnlyListBenchmarks` and checked by
`StatelessListVerification`; measured in
[benchmark note 0019](../benchmarks/0019-stateless-session.md)), and the guide and specification
updates (`sessions.md`, `queries.md`, `diagnostics-reference.md`, `specification.md` §8 item 5) are
built. Two deviations from the test plan:

- **The NHibernate contender is `NHibernateOrderWrites`, not `NHibernateOrderStore`.** The store's
  mapping keeps the version as a plain property and omits `customer_id`, so its stateless writes would
  neither check the version nor send every column Torpor's do. The contender has a mapping of its own
  (a `<version>`, every column), one instance per variant (without a batch size, and with
  `adonet.batch_size` and `adonet.batch_versioned_data`, which NHibernate needs to batch the updates of
  a versioned entity), and the host's `StatelessWriteVerification` proves, before anything is measured
  and only when a run selects these benchmarks, that every contender commits once and checks the
  version, writes the same row for an insert, expects `ExpectedUpdates = 1` in both
  `VerifyUpdateAsync` and `VerifyLoadAndUpdateAsync` for Torpor stateless `UpdateMultiple` (amended
  in `#142`, 2026-12-21), and expects one statement per row for the remaining update contenders in
  both update and load, change, and update (the columns of an update differ by API: a stateless
  session and NHibernate send every updatable one, the tracked session the ones that changed).
- **The update benchmarks are split across two classes.** Instead of measuring load, change, and
  write inside `StatelessUpdateBenchmarks`, that class isolates only the flush/write phase
  (`ISession` opens, loads, and changes its orders before the clock starts, as the stateless
  contenders' instances are pre-loaded), whereas `StatelessUpdateLoadedBenchmarks`
  (`*StatelessUpdateLoaded*`) opens the session, loads by number, annotates every order, and writes
  or flushes whole inside the measured call for every contender.

The session and `Session` share their lifecycle in the `SessionLifecycle` struct (begin, dispose, once
and idempotent, the end of a transaction, the user's transaction, the disposed and discarded flags and
the `SessionState` they give); each keeps its policy.

**Alternative: the stateless source as a member of the full tracker** (an earlier draft): it has
`TPersistence` in scope, but reaching it through `EntityTrackers.For` builds the entry table, the
owner guards and the collection loaders' owner binding for a session that tracks nothing, and the
`Index` of its writes would still have to name something other than an entry. Not recommended.

**Rejected: NHibernate's `SetBatchSize`** (deferred batching: statements are queued and sent when
the batch is full, or at some later point; **pinned** on NHibernate 5.7.1: `SetBatchSize` throws
`NotSupportedException` unless the factory sets `adonet.batch_size`, a factory that sets it batches
without the call, a full batch leaves at the statement that fills it, and a partial one waits for
the commit, for any read of the same session (it was found by `Get`), for `FlushBatcher`, or, with
no transaction, for the disposal of the session: until then the rows are in no other connection's
view). It brings back pending work and a flush point the caller does not see: a
`Get` after an `Insert` may not find the row, a failure surfaces on an unrelated later call, and
"each write runs immediately" (specification §8 item 5) no longer holds.

**Rejected: no batching in the first version.** A job could open a transaction and call `Insert` in
a loop, but that is one round trip per row; a bulk API that is slower than `ISession.Add` plus
`Flush` (one batch) defeats its purpose. Hibernate ORM 7 settled on the same three calls
(`StatelessSession.insertMultiple`, `updateMultiple` and `deleteMultiple`, each taking a `List<?>`,
since 7.0 and incubating; confirmed against the Hibernate 7.0 Javadoc on 2026-12-16). The same
interface has `upsertMultiple` and `getMultiple`, and `upsert` since 6.3: **none of them is offered
here**: an upsert is not among the writes this decision names, and `getMultiple` belongs to the
reads (Decision 5).

## Decision 5: reads are untracked

**Rows are hydrated by an untracked reader, supplied at the rows seam, not by a tracker mode**
(changed after review; an earlier draft added an `Untracked` value to ADR-0032's tracker mode). The
reader, `UntrackedEntities<TEntity, TId, TSnapshot, TPersistence, TOwnership>`, is created per
entity type from the `EntityModel` (Decision 1) and does, per row, `VerifyRow`, `ReadId`, `Hydrate`
and `AttachLoaders` with the stateless session's loaders, and nothing else: no entry, no snapshot,
no identity map, no staging. Where each read path picks it:

- **The rows consumers are already generic.** `EntityList<TEntity, TRows>`,
  `UniqueEntity<TEntity, TRows>`, `EntityRowList` and `GroupedEntityList` take
  `TRows : struct, IEntityRows<TEntity>`. The stateless session supplies
  `UntrackedRows<TEntity, TColumns>`, an `IEntityRows<TEntity>` over the reader; its `Staging` is a
  staging that does nothing, since nothing is published, and `Stage` is ignored. Each row stays a
  constrained call on a struct, and the tracked rows (`EntityRows<TEntity>`,
  `EntityRows<TEntity, TColumns>`) do not change.
- **Native SQL: `IEntityRowsSource.EntityRowsOf<TEntity>`** (`IEntityRowsSource.cs:19` before slice 3)
  was where a session said how `AddEntity`'s rows became entities; it returned the concrete tracked
  `EntityRows<TEntity>` (`Session.cs:694` before slice 3), which `SqlEntityQuery<TEntity>` stored
  (`SqlEntityQuery.cs:32` before slice 3). Slice 3 changed the seam to create the typed entity query
  instead (`ISQLQuery<TEntity> EntityQueryOf<TEntity>(...)`, called by `SqlQuery.AddEntity`), and
  made the query class take its rows type as a parameter (`SqlEntityQuery<TEntity, TRows>`), so
  `Session` returns it over `EntityRows<TEntity>` and `StatelessSession` over `UntrackedRows`.
- **Criteria and `Get`** reached the tracker directly before slice 3:
  `SessionCriteria` built `EntityRows<TEntity, OrderedColumns>` over `commands.Tracker`, and
  `EntityById` called `_tracker.Load`. Now the
  stateless session reuses the criteria's definition, statements and `FetchingQueryRun`, with its
  own commands object (`StatelessCriteriaCommands`) that supplies untracked rows, and its own
  by-identifier reader (`StatelessRowReader`).

ADR-0032 keeps its tracker mode at `Writable` and `ReadOnly`. Consequences:

- **Two reads of one row give two instances** (NHibernate's "data aliasing", documented). A job
  that updates both writes twice; the second update of a versioned entity fails stale. Reference
  equality is therefore never a test of row identity in a stateless session, not even within one
  call (see *Which instances are shared* below): code compares identifiers. The guide says so in
  its "Stateless sessions" section.
- **Every `Get` queries.** There is no cache to hit; a missing or invisible row gives `null`.
- **`ISession` and `IStatelessSession` never share instances.** An instance read by a stateless
  session and handed to `ISession.Add` is a new entity there (an `INSERT` that fails on the key
  while the row exists); handed to `ISession.Delete` it is deleted by identifier (ADR-0007). This is
  ADR-0031's table for an evicted instance, unchanged.

**References** stay as hydrated: `Unloaded(key)` for a non-null foreign key, `null` otherwise.
ADR-0022 already makes this safe: reading the field never queries and never throws, the key is
always readable, and there is nothing to load lazily, so nothing can fail after the session is
gone. To get the target, the job calls `Get` with the key, or fetches the reference in its query.
NHibernate returns an uninitialized proxy whose first access throws (**pinned**:
`SessionException`, "proxies cannot be fetched by a stateless session", not
`LazyInitializationException`; with field access even the identifier getter throws, since the proxy
cannot tell it from any other member); Torpor's answer to spec question 3 is that a detached
reference is the explicit `Unloaded(key)` state.

- **Collections.** Entities read by a stateless session receive a detached `PersistentBag<T>` whose
  loader is `StatelessCollectionLoader<TChild>`. What the bag permits depends on whether the query
  fetched the association:
  - **Unfetched collections** stay unloaded (`LazyCollections.IsInitialized == false`,
    `IList<T>.IsReadOnly == true`): any read or mutating member (`Count`, enumeration, indexer,
    `Contains`, `IndexOf`, `CopyTo`, `Add`, `Insert`, `Remove`, `RemoveAt`, `Clear`,
    `Initialize`) throws `LazyInitializationException` with a message naming the stateless session
    ("…was read by a stateless session, which never loads collections lazily. Fetch the collection in
    the query or read the children with a query of their own."), a dedicated internal message beside
    the one ADR-0031 adds for evicted bags.
  - **Fetched collections** (amended on 2026-12-17 in `#140`): when `ICriteria.Fetch` fetches the
    association, `PersistentBag.FillLoaded` initializes the existing bag
    (`LazyCollections.IsInitialized == true`) with its hydrated children and
    `StatelessCollectionLoader<TChild>` keeps its state read-only
    (`CollectionLoader<TChild>.IsReadOnly == true`, with no new collection type and no new field on
    `PersistentBag<T>`; `KeepsSnapshot` is `false`, so no `T[]` snapshot copy is allocated).
    `IList<T>.IsReadOnly` answers `true`; reads, `Count`, indexer reads and enumeration work, and
    every mutating member (`Add`, `Insert`, `Remove`, `RemoveAt`, `Clear`, and the indexer setter)
    throws `NotSupportedException` naming the child type, collection field, owner type and
    identifier, and saying that a stateless session never writes collection changes. (On an unfetched
    bag, every mutator still throws `LazyInitializationException` first because loading is checked
    before read-only state.)
  - **`ISession` receiving an entity with a stateless collection (unfetched or fetched):**
    `StatelessCollectionLoader.IsLoadedBy(session)` always answers `false`, so `ISession` treats it
    identically to a detached or another-session bag (ADR-0031, Decision 2 item 3 and Decision 3):
    `ISession.Initialize(bag)` / `InitializeAsync(bag)` throws `ArgumentException` ("belongs to
    another session"); `ISession.Initialize(owner, association)` throws `ArgumentException`
    (the owner is not tracked); `ISession.Add(owner)` rebinds the collection through
    `AdoptAdded`, `Reuse` (or `Wrap`) and `Rebound` into a new writable bag of that `ISession`
    over a copy of the fetched members (`Modified = true`, no snapshot), inserting `owner` as new
    (and cascading `Persist` along persisting edges); and `ISession.Delete(owner)` runs
    `AdoptUnseen`, replacing it with an uninitialized bag of that `ISession` so a `Cascade.Remove`
    flush loads children from the database by the owner's key and deletes them, never deleting
    untracked fetched instances directly. `Rebound` itself guarantees that a loaded read-only bag
    leaves modified (`_modified = true`) with no snapshot (`_snapshot = null`,
    `_unwrittenCount = 0`), so it can never enter a snapshot-keeping loader in an unmodified,
    snapshot-less state.

Rejected: an empty bag that accepts reads for unfetched collections. It would answer "this order has
no lines" for an order that has some, and an `ISession` that later receives the instance (through
`Add` or `Delete`) would rebind that empty, apparently initialized list as the truth (ADR-0009,
Decision 2). An unfetched bag stays uninitialized, and a bag of another session keeps that state
when an `ISession` rebinds it (`PersistentBag.Rebound`), so there it simply loads. NHibernate
documents that "collections are ignored by a stateless session"; what reading an unfetched one does
is **pinned** on 5.7.1: the field holds an uninitialized `PersistentGenericBag`, and its first read
(`Count`, enumeration) or `Add`, inverse side or not, throws `LazyInitializationException` ("failed
to lazily initialize a collection of role: ...Dossier._sheets, no session or session was closed"), the
same exception and rule as this decision's unfetched bag; `NHibernateUtil.Initialize` on it throws
`HibernateException`.

*The seam that enforces both rules* is the bag's loader, not the session. `AttachLoaders` installs
a `CollectionLoader<TChild>` in each bag: `StatelessCollectionLoader<TChild>` throws the stateless
`LazyInitializationException` from `ThrowIfDisconnected`, `Load` and `LoadAsync` when unfetched,
and is constructed with `readOnly: true` while overriding `ReadOnlyMessage(owner)` (plus populating
inverse back-references via `LinkLoaded` and owning the edge's selects for `Fetch`), so
`CollectionLoader.ThrowIfReadOnly(owner)` refuses every mutation once loaded while keeping
`IsLoadedBy` false for `ISession` rebinding. Neither `ICollectionSource` nor ADR-0031's
`_detached` flag is needed.

**Fetch.** `ICriteria.Fetch` supports **both** many-to-one references and **one-to-many
collections** (inverse and key-owning; amended on 2026-12-17 in `#140`). Criteria is the only
fetch entry point on `IStatelessSession`: Torpor has no HQL (Deviation 11), and
`IStatelessSession` has no `Get(id, association)` overload.

- **Many-to-one references:** after the root rows, one statement reads the distinct keys
  (`StatelessReferenceFetch`), the targets are hydrated untracked, and each owner's field becomes
  `Loaded(target)`.
- **One-to-many collections:** after the root rows, `CollectionFetch<TChild>` (reused over the
  narrow `ICollectionFetchSource` port implemented by `StatelessCollectionSource`, sharing query
  preparation, `ExecutionProgress`, and array error translation with `CollectionChildrenReader` via
  `CollectionBatchQuery`) reads the children untracked in one statement (`CollectionSelects` for a
  single owner, `CollectionArraySelects` with `KeyCollector` and
  `GroupedEntityList<TChild, UntrackedOrderedRows<TChild>>` for two or more), hydrates them with
  tenant filtering and row verification, fills each owner's existing bag via `FillLoaded`
  (triggering `StatelessCollectionLoader.LinkLoaded` to populate `OwnerReference` on inverse edges
  without extra queries) atomically after all fetches of the query succeed (with child collections
  left unfetched). The initial version refused collection fetches in `Fetch` to avoid a mutable
  detached bag whose changes are never saved; making the fetched bag read-only (Decision 5) closes
  that trap directly.
  Cascading or synchronising edits made to a collection (inserting new children and deleting removed
  ones) remains out of scope for `IStatelessSession` and requires a unit-of-work snapshot (Question
  16); inserting the child of a key-owning collection stays refused.

*Which instances are shared* (recommended: one per key per fetched association, per call). The
deduplication a reference fetch needs is already per call, in `ReferenceResolution`, which belongs
to one call (`ReferenceResolution.cs:13`): it asks each key once (`_asked`, `:25`, `:39`), maps each
row read to its key (`_read`, `:27`, `:56-61`) and writes that one instance into every owner holding
the key (`Write`, `:84-92`). What depends on the identity map is around it: `ReferenceFetch.Resolve`
first asks the tracker for a tracked target and for one an earlier fetch of the call staged
(`TryFind`, `TryFindStaged`, `ReferenceFetch.cs:97-104`), and `Complete` reads each row's key
through the tracker (`IdOf`, `ReferenceResolution.cs:50-60`). For a stateless call, both go through
the untracked reader: no target is ever tracked or staged, so every key is read, and `IdOf` is the
persistence's. So within one call two orders of one customer share the customer instance, owned by
that fetch's `ReferenceResolution`; a second call reads new instances. Two fetched associations of
one call that reach the same type (an order's billing and shipping customer), and a fetched target
of the root's own type (an employee and its manager), **may give two instances of one row**: each
fetch has its own resolution, and the root rows are not in any. That is the data aliasing above,
within a call. A per-call map owned by the call's fetch run (`FetchingQueryRun`), keyed by type and
identifier and shared by every reference fetch and the root rows, would remove it at the cost of a
map per call; it is not taken (question 12, decided).

*Note (2026-12-17, `#140`):* the slice 3 collection-fetch refusal was replaced by
`CollectionFetch<TChild>` over `StatelessCollectionSource` and `StatelessCollectionLoader`
(criteria collection `Fetch`, inverse and key-owning), `EntityModel` passing
`CollectionSupportOf` to `AssociationLoaders.Stateless`, and `CollectionLoader.IsReadOnly` /
`CollectionLoader.ThrowIfReadOnly` making fetched bags read-only (while leaving slice 3's unfetched
loader behaviour intact); `IStatelessSession` and the write source/elements now take
`IEnumerable<TEntity>` instead of `IReadOnlyCollection<TEntity>`.

`Fetch` of a **collection** was refused in the first version and is now allowed (see *Collections*
and *Fetch* above).

**Native SQL.** `CreateSQLQuery(...).AddEntity<T>()` hydrates untracked; an `AddEntity(EntityRefresh)`
value is accepted and has no effect, since no tracked instance exists to refresh. Projections,
scalars and `ExecuteUpdate` behave as in `ISession`, except that nothing is ever flushed before
them: the stateless origin always answers `ExecuteOnly` (`IQueryOrigin.ExecutionFor`, as
`UnflushedOrigin` does for lazy loads). `ICriteria.SetReadOnly` and `ISQLQuery.SetReadOnly`
(ADR-0032) are accepted and have no effect: nothing a stateless session reads is ever written by
it.

**Large reads: paging, not streaming, in the first version** (recommended). The context cites jobs
of a hundred thousand rows, but reads offer only `List()` and `UniqueResult()`, as `ISession`'s do:
neither `ICriteria<TEntity>` nor `ISQLQuery` has a streaming result today. A `List()` of the whole
table holds every instance at once, which the session itself no longer does but the list does. A job
reads in pages: `OrderBy` the key with `Take(n)`, and a `Where` on the last key read (keyset
paging), or `Skip`/`Take`. Streaming (an `IAsyncEnumerable<TEntity>` result, NHibernate's
`IQuery.Enumerable`, Hibernate's `ScrollableResults` and `getResultStream`) suits a stateless
session better than `ISession`, since nothing is staged or published, but the statement guard
refuses every other call of the session while a reader is open (ADR-0006, Decision 11), so a job
could not write through the same session while it streams. The first version does not offer it
(question 11, decided).

**Tenancy.** Reads verify each row's tenant before its key (`VerifyRow`) and every generated read
binds the tenant predicate (ADR-0013, Decision 5); a row of another tenant read by native SQL
throws `TenantMismatchException`, as in `ISession`. Writes admit or verify as in Decision 2.

**Locks.** `Get(id, lockMode)`, `Refresh(entity, lockMode)` and `ICriteria.SetLockMode` take row
locks (`Upgrade`, `UpgradeNoWait`, `UpgradeNoKey`) and need a transaction of the session, refused
before any statement otherwise (`LockTransactionRule.RequireTransaction`). There is no tracked
instance to compare, so a locked `Get` simply returns the row it locked. `LockMode.Force`, which
increments the version of a tracked entity, is refused with `InvalidOperationException` by `Get`
and `Refresh` (as `ISession.Get` refuses it for an untracked identifier) and with
`ArgumentOutOfRangeException` by `SetLockMode`, as today. `LockMode.None` is a plain read.

**Rejected: an identity map per call or per session** ("stateless, but `Get` of one key twice
returns one instance"). Per session it is a first-level cache by another name, the memory this
session exists to drop; per call it is what the reference fetch above already does, where it
matters.

*Built in slice 3.* `StatelessRowReader` implements `Get`, `GetAsync`, `Refresh`, `RefreshAsync`,
row-lock validation and the `LockMode.Force` refusal for `StatelessSession` over `StatelessReaders`
and `IQueryOrigin`. `UntrackedEntities` composes
`EntityReader` (shared with `EntityTracker`) so tenant predicates, row tenant verification and
select binding live in one place, and exposes `HasSameIdentity` so `IEntityRows.IsSameEntity` lets
`UniqueEntity` keep the first instance across duplicate untracked rows of one entity while tracked
rows keep reference equality. `IQueryOrigin.ExecutionFor` is answered directly (with
`ExecuteOnly.Instance` on `StatelessSession` and `UnflushedOrigin`), and `QueryRun` requires
`IFlushingQueryOrigin` for any non-`ExecuteOnly` execution. `IEntityRowsSource.EntityQueryOf`
supplies `SqlEntityQuery<TEntity, EntityRows<TEntity>>` (constructed with `IReadModeSource` and
`ReadMode.NoPromotion` until `Prepare` resolves the call's mode) and
`SqlEntityQuery<TEntity, UntrackedRows<TEntity>>`.
`StatelessCriteria` and `StatelessCriteriaCommands` share rendering, parameter binding and counts
with `SessionCriteria` and `CriteriaCommands` via `CriteriaCommandBuilder`; `CriteriaCommands`
keeps synchronous exceptions on binder failures for `ISession.CountAsync` while
`StatelessCriteriaCommands` faults the returned task through `CriteriaCommandBuilder.TryPrepare`.
`StatelessAssociationFetch` originally refused collections at `Fetch` (later changed in `#140` /
slice 7 for `#139` to return `CollectionFetch<TChild>` over `StatelessCollectionSource` and
`StatelessCollectionLoader` for read-only collection fetches alongside `…Multiple` accepting
`IEnumerable<TEntity>`), `StatelessReferenceFetches` validates the target type
before root SQL runs, and `StatelessReferenceFetch` resolves targets once per key through `StatelessReferenceTargets` without
caching; `StatelessCollectionLoader` leaves `IsLoadedBy` false so a tracked session rebinds
stateless bags on `Add` or `Delete`.

## Decision 6: hosting

**Recommended: `AddTorpor` also registers `IStatelessSession` as scoped**, opened from the same
singleton factory with the same rules as the scoped `ISession`: refused from the root provider
when `TorporOptions.ValidateScopes` is on or the factory requires a tenant; the tenant resolved for
the scope (`ITenantResolver` or `TorporOptions.TenantResolver`) and, under database routing, its
route. `DefaultFlushMode` does not apply. The scope disposes it.

- **An unused registration costs nothing:** the session opens its connection on first use, and a
  scope that never resolves `IStatelessSession` never creates one.
- **A scope that resolves both gets two sessions and two connections**, with no shared transaction
  and no shared instances. The guide says so; a job uses one or the other.
- **One tenant per scope.** Before this slice the scoped `ISession` registration called the
  resolver itself when it opened the session (ADR-0013, Decision 9). With two session types, the
  tenant is resolved once per scope into an internal scoped holder that both registrations read, so
  the two sessions of a scope can never see two tenants. **This changed how the scoped `ISession`
  gets its tenant**: it reads the holder instead of calling the resolver itself. The holder caches
  only the resolved tenant, never a failure: if an initial resolution in a scope fails (for example,
  before the scope's tenant context is populated) and the tenant is set afterwards in that same
  scope, a later resolution retries and succeeds, matching the DI behaviour where a throwing scoped
  resolution is not cached. What ADR-0013 Decision 9 promises held unchanged (the resolver taken
  from that scope, called once per scope once resolved, a missing resolver or tenant failing before
  the session opens with same-scope recovery afterwards, and the root-provider guard whenever
  tenancy is active); regression tests pinned it before the holder replaced the call (slice 5).
- **The route is not shared, so two sessions of a scope can reach two databases.** Under database
  routing the factory resolves the route each time it opens a session, below the holder, which keeps
  the tenant only. A scope that resolves both session types asks the registry twice about the same
  tenant; a registry that answers differently in between (a route changed at run time) sends the
  two sessions of that scope to different databases. A route failure does not undo the tenant: the
  scope keeps it, so correcting the tenant takes a new scope.

*Built in slice 5.* `ScopedTenant` (internal, `Torpor.Hosting.MultiTenancy`) is the per-scope
holder: registered scoped with an explicit factory, it is built with the scope's provider and the
`OwnedTenantResolver`, and `Resolve()` keeps the tenant the resolver produced and never a failure (a
throwing resolution leaves it empty and the next one in the scope asks again). It locks itself, so it
does not depend on how the container serializes one scope. Both registrations go through two private
helpers of `AddTorpor`: `ScopedFactory<TSession>` (the root-provider guard, whose message now names
the service, `ISession` or `IStatelessSession`) and `TenantIn` (the holder when the factory requires
a tenant, else none). `IStatelessSession` is registered scoped with `OpenStatelessSession`; it has no
flush mode to set. The scope disposes it (it is `IDisposable`, so a synchronous scope disposes it
too). The services a `TenantConnectionProvider` factory receives refuse `IStatelessSession` and its
enumerable as they refuse `ISession`. What the implementation found:

- **The route is resolved per opening, not per scope.** `SessionFactory` resolves the route inside
  `OpenSession(tenant)` and `OpenStatelessSession(tenant)`, below the holder, and `Torpor.Hosting`
  reaches no internal of the core. A scope with `ISession` alone resolves its route once (as
  before); a scope that resolves both asks the registry twice, **about the same tenant** (pinned:
  `[tenant, tenant]`), and the resolver is still called once. Sharing the route as well would need
  an internal seam in the factory; not built (see the consequence above).
- **A route failure keeps the tenant.** The holder holds the valid tenant before the route is
  looked up, so a tenant without a route fails each session of the scope with the same error, and a
  route registered afterwards is found without calling the resolver again (before the holder, the
  retry called it again). That is ADR-0013's "called once per scope once resolved", and a route
  failure is not a tenant failure.
- **A resolver that resolves a session is refused.** Before the holder, a resolver whose factory
  asked the scope for `ISession` recursed without bound (observed on the slice 2 code: the test host
  never finished; a depth counter showed the factory re-entered 31 times). The holder now throws an
  `InvalidOperationException` saying a tenant resolver must not resolve a session, for either session
  type in either position, and forgets that it was resolving, so nothing is left stuck.
- **Nothing in the existing hosting suites changed** (apart from two tests renamed for what they
  check). Every one of the 78 tests of the suite passed unchanged against the holder. They did not
  catch a transient holder (the new tests do, by hanging or failing: the guard above needs a scoped
  holder); a singleton holder, a holder that caches a failure and an `ISession` that bypasses the
  holder each fail 9, 10 and 14 tests, existing and new.

**Alternative: no registration.** A job resolves `SessionFactory` and opens a stateless session
itself, owning its disposal, as `AddTorpor`'s remarks already advise for global sessions. It keeps
the container's surface minimal, but every tenant-aware job then repeats the scope's tenant
resolution by hand (question 6, decided: the scoped registration).

## Decision 7: `SessionContext` and `[Sql]`

**Out of scope for the first version.** A generated context (ADR-0023) wraps an `ISession`: its
repositories' `Add` and `Delete` mark entities, its `[Sql]` and signature queries return tracked
entities, its `Flush` and transactions are the unit of work's. None of that maps onto a stateless
session without a second generated surface (a stateless repository with `Insert`, `Update`,
`Delete`, and queries that return untracked entities). A stateless job uses the session directly.
Whether the generator should emit a stateless context, from the same `[Aggregate]` list or a new
attribute, was question 7, decided: not in the first version; TORP0140 to TORP0144 stay held for
its diagnostics.

## Decision 8: observability

- **Statements are observed exactly as `ISession`'s** (ADR-0028, Decision 1): every statement and
  batch goes through `SessionConnection`, so the statement log, the `torpor.statement` activity and
  its tags (`torpor.session.id` from the same counter, `torpor.transaction.id` inside a
  transaction) are unchanged.
- **No flush activity and no flush metrics.** There is no flush: `torpor.flush`,
  `torpor.flush.statements` and `torpor.flush.tracked_entities` are never recorded by a stateless
  session. A multiple call is one batch statement, which carries its own size.
- **`torpor.stale_object.failures`** counts a stateless stale write like any other, tagged with
  its entity type.
- Whether activities and log events should say which kind of session sent them
  (`torpor.session.kind = stateless`) was question 8, decided: not in the first version, since
  the session id already distinguishes sessions, and the tag would cost a lookup on every statement.

## Decision 9: diagnostics and runtime errors

**No build-time diagnostic is needed by the first version.** Everything a stateless session refuses
depends on the call, not on the mapping, except the insert of a key-owning collection's child,
which the generator could see only at a call site whose type argument is known; a run-time refusal
with a precise message serves better. **TORP0140 to TORP0144 stay reserved** for a stateless
context (Decision 7) or such a call-site check, should the owner want them. TORP0130 to TORP0134
are unused elsewhere and are not claimed here.

The run-time refusals and their messages (every message names the entity type, and the identifier
where there is one):

| When | Exception | Message (gist) |
| --- | --- | --- |
| `Insert` of a key-owning collection's child | `InvalidOperationException` | "'{Child}' is the child of the key-owning collection '{Owner}.{collection}' (ADR-0019): its owner's key is not part of the entity, so a stateless session cannot insert it. Insert it through its owner's collection in an ISession." |
| `Update` of an entity with nothing to update | `InvalidOperationException` | "'{Entity}' has no column a stateless update can set: its columns are its key and tenant, and it has no version." |
| `Update` of an entity mapped `Mutable(false)` (ADR-0032) | `InvalidOperationException` | "'{Entity}' is mapped Mutable(false): its rows are never updated." |
| Reading, or mutating, an unfetched collection of an entity it read | `LazyInitializationException` | "Could not load the {Child} collection '{collection}' of {Owner} '{id}': it was read by a stateless session, which never loads collections lazily. Fetch the collection in the query or read the children with a query of their own." |
| Mutating a collection fetched by a stateless session (`Add`, `Insert`, `Remove`, `RemoveAt`, `Clear`, indexer setter) | `NotSupportedException` | "Cannot modify the {Child} collection '{collection}' of {Owner} '{id}': it was fetched by a stateless session, which never writes collection changes." |
| `Get` or `Refresh` with `LockMode.Force` | `InvalidOperationException` | "LockMode.Force increments the version of an entity a session tracks; a stateless session tracks none. Update the entity instead." |
| A lock without a transaction of the session | `InvalidOperationException` | `LockTransactionRule`'s existing message |
| `Refresh` of a missing or invisible row | `ObjectNotFoundException` | a dedicated internal message: "No '{Entity}' with identifier '{id}' exists, or it is not visible to this session: it cannot be refreshed." (distinct from the dangling-reference message) |
| 0 rows on `Update` or `Delete` | `StaleObjectStateException` | the existing message |
| A tenant set to another tenant | `TenantMismatchException` | the existing messages, with the operations `insert` and `update` added to `TenantOperations` (`delete` exists); the verification when a write is bound names the operation `write binding` (`TenantOperations.WriteBinding`, which the flush uses) |
| Any call on a faulted session | `InvalidOperationException` | "The stateless session must be discarded: a write's outcome is unknown, a committed write could not be accepted, a database call failed inside its supplied transaction, or its transaction ended with an unknown outcome. Dispose it and open a new one." |
| Unmapped entity, wrong `TId`, disposed session, a call while a statement reads, `BeginTransaction` refused | as `ISession` | the existing messages |

## Deviations from NHibernate

1. **`Insert` returns nothing** (NHibernate returns the identifier, **pinned**: the assigned one):
   Torpor's identifiers are assigned by the application.
2. **A version is advanced after the statement succeeds** (Decision 2, item 5). NHibernate sets the
   next version on the instance before it runs the update (**pinned**, Decision 2, item 5).
3. **Batching is explicit** (`InsertMultiple`, `UpdateMultiple`, `DeleteMultiple`); there is no
   `SetBatchSize` and no deferred statement (Decision 4).
4. **Every update and delete is checked**, versioned or not, and an update of a missing row throws
   `StaleObjectStateException` (**pinned**: NHibernate does the same for every update, and for a
   versioned delete; its unversioned delete of a missing row throws the base `StaleStateException`).
5. **`Insert` of a key-owning collection's child is refused** (**pinned**: NHibernate inserts it
   with a `NULL` key column).
6. **A detached reference is `Unloaded(key)`**, never a proxy that throws (**pinned**: NHibernate's
   stateless many-to-one is a proxy whose read throws `SessionException`).
7. **Reading a collection of a stateless entity throws `LazyInitializationException`** with a
   message of its own (**pinned**: NHibernate throws the same exception on the first read or `Add`,
   with its generic "no session or session was closed" text).
8. **Collection `Fetch` returns a read-only bag.** In the initial version (2026-12-11), collection
   `Fetch` was refused; on 2026-12-17 (`#139`) the owner amended Question 4 to allow collection
   `Fetch` in criteria (`SelectMode.Fetch` parity; Torpor has no HQL, Deviation 11), returning a
   loaded collection. Where NHibernate 5.7.1 (**pinned**) returns a mutable detached
   `PersistentGenericBag` whose changes are silently ignored unless explicitly saved, Torpor
   returns a read-only `PersistentBag` (`IList<T>.IsReadOnly == true`) whose mutating members throw
   `NotSupportedException` so accidental collection edits never disappear silently.
9. **`Refresh` of a missing row throws `ObjectNotFoundException`** (**pinned**: NHibernate throws
   `UnresolvableObjectException` itself, "No row with the given identifier exists", and not its
   subclass `ObjectNotFoundException`, for a row deleted after the read and for an instance that
   never had one).
10. **A supplied connection needs its transaction** (ADR-0018): NHibernate's
    `OpenStatelessSession(DbConnection)` takes a connection alone (from the 5.7.1 source).
11. **Only criteria and native SQL**; no HQL, `QueryOver` or LINQ, as for `ISession`.
12. **A scoped registration in hosting** (Decision 6); NHibernate has no container integration.
13. **After a rejected statement, `Commit()` throws.** Inside a transaction, a statement the server
    rejected makes Torpor's transaction rollback-only, and its `Commit()` throws
    `InvalidOperationException`. NHibernate's `Commit()` does not throw after a rejected statement
    (**pinned**: PostgreSQL refuses every later statement of the aborted transaction, with `25P02`,
    and the commit completes), so a port that commits after catching the failure sees a different
    outcome. This is Decision 3's "one rule for rollback-only".
14. **`List()` on duplicate rows of one entity returns distinct instances.** With no per-call
    identity map (question 12), native SQL `List()` over two rows of the same entity (such as a
    join) hydrates two separate instances with the same identifier, whereas `ISession` returns
    the same tracked instance twice. `UniqueResult()` compares mapped identifiers and returns the
    first instance.

## Consequences

- A new public interface and new public members on `SessionFactory`, `SessionBuilder` and
  `SqlQueryHandler`; nothing existing changes shape, so no commit needs `!`.
  Slice 8 (`#142`) also adds public `IColumnArrayUpdateDialect`, `ColumnArrayUpdateColumn`, and
  `ColumnArrayUpdateStatement` (`Torpor.Sql.Syntax`; `Accept` throws `NotSupportedException` for
  dialects without `IColumnArrayUpdateDialect`), public `IColumnArrayBinder`, `ColumnSliceLease`,
  and `ColumnSliceRentals` (`Torpor.Sql.Binding`; the lease and tracker are
  `[EditorBrowsable(EditorBrowsableState.Never)]`, single-owner, and non-copyable), and
  `static virtual` `SupportsUpdateSlices` and `BindUpdateSlices` on `IEntityPersistence` (defaults
  return `false` / throw `NotSupportedException` so existing implementations keep compiling).
  `ITransactionOwner`'s
  outcome, the write executions' seam, `EntityWriter`, `ColumnArrayUpdateExecution`, the untracked
  reader and rows, `IEntityRowsSource`'s new shape, `EntityStatements.FullUpdate`, and
  `EntityStatements.ColumnArrayFullUpdate` are internal.
- The write executions are generalized over a write source and a cursor type, and the tracker's
  binding moves into `EntityWriter`, which the tracker then composes (slice 1). That is the
  riskiest change of this ADR, because every flush runs through it; it landed as a refactor of its
  own, checked by the existing flush tests and write allocation tests before anything uses it. Its
  benchmarks (`*InsertMany*`, `*UpdateMany*`, `*LoadModifyFlush*`) are the coordinator's to run.
- The read side gains a second rows type and the native entity query takes its rows type as a
  parameter; the tracked rows, the tracker and its two modes (ADR-0032) are unchanged.
- The scoped `ISession` of a tenant-scoped host reads its tenant from the per-scope holder instead
  of calling the resolver itself (Decision 6). The behaviour ADR-0013 Decision 9 specifies is kept,
  and a regression test pins it.
- A stateless `Update` writes every column: wider statements than `ISession`'s, and a `jsonb`
  document is serialized and sent on every update. That is the cost of having no snapshot, and the
  reason `ISession` stays the default for edits.
- Instances read statelessly are plain objects with a `PersistentBag` in each collection field:
  unfetched collections throw `LazyInitializationException` on read or mutation, and fetched
  collections are initialized read-only bags whose mutating members throw
  `NotSupportedException`. Cascading writes or synchronising collection changes remains out of
  scope.
- Two session types in one scope means two connections; the guide's hosting page says when to use
  which.
- After a rollback the instances a stateless session wrote may hold versions the rows do not
  (Decision 3); the guide says to re-read them.

## Open questions for the owner

1. **API shape**: a separate `IStatelessSession` with no shared base (recommended, NHibernate's
   shape), or a shared read-only base interface for `Get`, `Query` and `CreateSQLQuery`?
   **Decided** by the owner on 2026-12-11: the recommended default.
2. **Batching**: explicit `InsertMultiple`, `UpdateMultiple`, `DeleteMultiple` sending one batch
   per call (recommended), the same with a chunk size, NHibernate's deferred `SetBatchSize`, or no
   batching in the first version?
   **Decided** by the owner on 2026-12-11: the recommended default.
3. **Collections of a stateless read**: a detached bag that throws `LazyInitializationException` on
   first read (recommended), or an empty bag?
   **Decided** by the owner on 2026-12-11: the recommended default.
4. **Collection fetch**: refused by `Fetch` (recommended for the first version), or allowed,
   filling a detached bag that never loads again and whose changes are never written?
   **Decided** by the owner on 2026-12-11: the recommended default. **Amended** by the owner on
   2026-12-17 (`#139`): allowed in criteria, returning a loaded **read-only** collection whose reads,
   `Count` and enumeration work and whose mutating members (`Add`, `Insert`, `Remove`, `RemoveAt`,
   `Clear`, indexer setter) throw `NotSupportedException` (inverse `OwnerReference` populated;
   unfetched collections unchanged).
5. **Key-owning children**: refuse their `Insert` (recommended), or add
   `Insert(child, owner, association)` that binds the owner's key from an owner the caller names?
   **Decided** by the owner on 2026-12-11: the recommended default.
6. **Hosting**: register `IStatelessSession` as scoped next to `ISession`, with one tenant per
   scope (recommended), or register nothing and let jobs open it from `SessionFactory`?
   **Decided** by the owner on 2026-12-11: the recommended default.
7. **Contexts**: no stateless `SessionContext` and no stateless `[Sql]` in the first version
   (recommended), or a generated stateless context from the same `[Aggregate]` list (TORP0140 to
   TORP0144 held for it)?
   **Decided** by the owner on 2026-12-11: the recommended default.
8. **Observability**: no session-kind tag (recommended), or `torpor.session.kind` on statement
   activities and log events?
   **Decided** by the owner on 2026-12-11: the recommended default.
9. **Rollback**: a stateless session stays `Open` after an explicit rollback (recommended), or is
   faulted like `ISession`, so a job cannot go on with instances whose versions the rollback undid?
   **Decided** by the owner on 2026-12-11: the recommended default.
10. **A stateless fetch of one association**: none in the first version (recommended: `Get` of the
    key, or a criteria with `Fetch`), or Hibernate 6's `StatelessSession.fetch(association)`
    (unverified against Hibernate 6; option rejected) as `Initialize(owner, association)` on `IStatelessSession`, for references only?
    **Decided** by the owner on 2026-12-11: the recommended default.
11. **Streaming reads**: paging only in the first version (recommended: `Take` with keyset or
    `Skip`), or an `IAsyncEnumerable<TEntity>` result on a stateless criteria and native query,
    NHibernate's `Enumerable` and Hibernate's scroll, during which the session refuses every other
    call?
    **Decided** by the owner on 2026-12-11: the recommended default.
12. **Shared instances within a call**: one instance per key per fetched association, owned by
    that fetch's `ReferenceResolution` (recommended; two associations to one type, or a target of
    the root's type, may alias), or one per-call map owned by the fetch run, shared by every
    reference fetch and the root rows?
    **Decided** by the owner on 2026-12-11: the recommended default. The guide states that reference
    equality between two instances of one row is not guaranteed, even within one call.
13. **The write seam's internal shape** (Decision 4): an `EntityWriter` composed by the tracker and
    by the stateless source, a `WriteSource` base and a struct cursor type parameter on `Execute`
    (recommended), with the class-level `WriteExecution<TWrites>` taken instead if slice 1 measures
    the generic virtual call; or the stateless source inside the full tracker?
    **Decided** by the owner on 2026-12-11: the recommended default. Slice 1 built the class-level
    shape without measuring the generic virtual call, which is a deviation from this answer,
    reported to the owner on 2026-12-16 (Decision 4).
14. **Where untracked reads are chosen** (Decision 5): an untracked reader and rows type supplied
    at the rows seam, with `IEntityRowsSource` creating the typed native entity query (recommended),
    or a third tracker mode (ADR-0032's earlier draft)?
    **Decided** by the owner on 2026-12-11: the recommended default.
15. **Native SQL handler members**: `SqlQueryHandler.Complete` and `SqlQuery.IsPreparedBy` typed on
    the internal `IQueryOrigin` (recommended), or a stateless overload of each?
    **Decided** by the owner on 2026-12-11: the recommended default.
16. **Cascade and synchronising a collection** (added 2026-12-17, `#139`): should `IStatelessSession`
    cascade writes from or synchronise changes to a collection (inserting new children and deleting
    removed ones)? Both require a snapshot (the unit of work this session avoids) and inserting the
    child of a key-owning collection stays refused. **Open**, out of scope for `#139`.

## Test plan

- **NHibernate reference tests first** (`tests/Torpor.Reference.NHibernate/Stateless/`, PostgreSQL
  Testcontainers, NHibernate 5.7.1; a stateless session takes no interceptor, so the suite's
  `TracingNpgsqlDriver` records its statements; **done in slice 1**, 39 tests, the results in the
  text above), one test per observation: `Insert` sends its statement before any commit and returns the identifier; `Update` sets
  every column; a versioned `Update` increments the version, and when the instance holds the new
  value (before or after the statement, and after a stale failure); an update and a delete of a
  missing row, versioned and unversioned (exception type, and whether one is thrown); two `Get`s of
  one row give two instances; reading a lazy collection and a lazy many-to-one of a stateless
  entity (exception type and message); a criteria and an HQL `join fetch` of a collection;
  `Insert` of a parent with a cascading collection (children not inserted) and of a unidirectional
  one-to-many child (what its key column receives); `Refresh` of a missing row; `SetBatchSize` and
  when a partial batch is sent; the session's usability after a rollback.
- **Unit tests** (`tests/Torpor.Tests/Sessions/Stateless/`, the scripted driver of
  `tests/Torpor.Tests/Sessions/Fakes/`; written in slice 2 for the single writes, the opening and the
  failure table, and for the multiple calls, the reads and the rest in their slices. The executions'
  `BeforeSendSignalTests` are slice 1's), sync and async for every call: the statement text and
  parameters of `Insert`, `Update` (every updatable column, version checked, tenant appended) and
  `Delete`; `Insert` followed by `Update` with a `null` counter version, in the same session and in
  another (`AcceptInsertedVersion` sets seed `1` after success, leaving it `null` on failure, and
  `Update` checks `1` and advances to `2`, never stale); a nullable converted or plain `xmin`; a
  converter that throws for the seed, the next counter and the returned `xmin` and an acceptance
  that throws, in each place of the failure table (`VersionFailingPersistence` in
  `tests/Torpor.Tests`, generated persistence over the fake database in
  `tests/Torpor.Samples.Tests`);
  version advance and `xmin` acceptance only after success; 0 rows stale for update and
  delete, instance unchanged; the key-owning child refused; collections ignored on insert and
  update, no cascade on delete; the failure table of Decision 3 row by row (server error, stale,
  unknown outcome, client failure before send, failed commit, rollback), outside, inside and over a
  supplied transaction; the multiple calls' executions per `WriteBatching` and profile, empty and
  `null` elements, all-or-nothing in memory; `Get` twice gives two instances and two statements;
  `Refresh` with and without a lock; references hydrated `Unloaded`, a reference `Fetch` sharing one
  target per key within a call, and two associations to one type giving two instances (Decision 5);
  an unfetched bag throwing `LazyInitializationException` on read and mutation; collection `Fetch`
  loading read-only bags (inverse, key-owning, 1 owner scalar and 2+ owners array, tenanted, empty
  collection, every mutating member throwing `NotSupportedException`, and `ISession` receiving a
  fetched instance); `…Multiple` accepting `IList<T>`, lazy
  `IEnumerable<T>` enumerated once, and empty sequences (while entity-type refusals throw before
  enumerating); native `AddEntity` with every `EntityRefresh` value; no flush before a criteria
  or native statement; locks need a transaction, `Force` refused; tenancy (row verification, fill on
  insert, foreign tenant refused on every write); `Insert` refusing a loaded reference target whose
  tenant is unset; `Update` of a `Mutable(false)` entity refused; opening through the factory and
  the builder with ADR-0018's validation order; the guard refusing a call from a converter; a
  counting persistence proving `Capture` and `Changes` are never called; no `EntityTracker` created
  by any call (the session's trackers stay empty); the write source holding no element after a call,
  successful or failed, and every rented array returned.
- **Hosting tests** (`tests/Torpor.Hosting.Tests`): the scoped registration, root-provider refusal,
  `ISession` and `IStatelessSession` resolved in the same scope in both orders (`ISession` then
  `IStatelessSession`, and `IStatelessSession` then `ISession`) receiving the same tenant with a
  single `ResolveTenant` call, and disposal by the scope. Regression coverage in the existing
  hosting suites, written before the holder replaces the call and kept after: a tenant-scoped
  host's scoped `ISession` resolves the resolver from its own scope, calls `ResolveTenant` once per
  scope once a valid tenant is resolved, fails before opening or routing with a registered null
  resolver or missing tenant, recovers in the same scope once the tenant is set after a failed
  resolution, and is refused from the root provider (ADR-0013, Decision 9).
- **PostgreSQL scenarios** (`tests/Torpor.Npgsql.Scenarios/Stateless/`), under JIT and as the Native
  AOT binary (`scripts/test-npgsql-aot.sh`): an import of parents then children with
  `InsertMultiple`; a paged read and `UpdateMultiple` of every row; a stale update between two
  sessions; an `xmin` entity inserted and updated statelessly; an entity with a null converted counter
  or a nullable converted `xmin` inserted and then updated, in the same session and in another; a
  tenant-scoped import; a stateless session over a supplied connection and transaction; a rollback
  and re-read; collection `Fetch` (1 owner scalar, several owners array, mutators throwing,
  tenanted isolation, and `ISession` hand-off); `UpdateMultiple` over `IList<T>` (`order.Lines`)
  and a lazy `IEnumerable<T>` enumerated once; and single-statement `UpdateMultiple` via `unnest`
  (`#142`, `StatelessUnnestUpdateScenarios`: counter and `xmin` versions, composite key with a
  native enum leaf, tenant isolation, duplicate keys, stale precedence over returned `xmin`
  converter failure, full type matrix including `byte[]`, `jsonb`, and native enums, `byte`/`sbyte`
  fallback, and `NpgsqlSlimDataSourceBuilder` without `EnableArrays()` fallback inside and outside a
  transaction; plus `StatelessUnnestUpdateTests` and
  `UpdateMultipleViaUnnestAllocatesNoEntryOrColumnArrayPerRow`).
- **Allocation tests** (`tests/Torpor.Allocations.Tests`, exact bytes, both target frameworks):
  `StatelessAllocationTests.ListAllocatesNoEntryPerRow`: `Query<Order>().List()` of N orders in a
  stateless session allocates the entities, their detached bags and the list, and no entry,
  snapshot or identity-map growth; it allocates less than the same list in an `ISession` by at
  least `N × sizeof(OrderSnapshot)`, and its bytes per row do not grow with N.
  `StatelessAllocationTests.InsertMultipleAllocatesNoEntry`: the bytes of `InsertMultiple` of N
  orders are the batch, its commands and parameters, compared with `Add` of N plus `Flush`.
  `StatelessAllocationTests.SingleInsertIsFlat`: N single inserts allocate N times one insert.
- **Benchmarks** (measured in [benchmark note 0019](../benchmarks/0019-stateless-session.md)):
  `EndToEnd/StatelessInsertBenchmarks` and `EndToEnd/StatelessUpdateBenchmarks`, with N = 1000 and
  10000 orders: `ISession` `Add` (or load and change) plus one `Flush` (baseline), stateless single
  writes in one transaction, stateless `InsertMultiple`/`UpdateMultiple`, and NHibernate's stateless
  session (one transaction, with and without `SetBatchSize`) through
  `Contenders/Hibernate/NHibernateOrderStore`. An `EndToEnd/StatelessListBenchmarks` reads N = 1000
  orders: tracked, read-only (ADR-0032), stateless, DTO projection. Filters to run:
  `*StatelessInsert*`, `*StatelessUpdate*`, `*StatelessList*`; controls `*InsertMany*`,
  `*UpdateMany*`, `*LoadManyById*`. (See Decision 4 for the two deviations built in slice 6,
  including `NHibernateOrderWrites`, `StatelessUpdateLoadedBenchmarks`, and
  `*StatelessUpdateLoaded*`.)
- **Guide**: `sessions.md` (a section "Stateless sessions": when to use one, immediate writes,
  `IEnumerable<T>` multiple calls, read-only collection `Fetch`, `ISession` hand-off, aliasing with
  reference equality not guaranteed even within one call, rollback and re-read),
  `queries.md` (the table of query styles gains "stateless: untracked, no lazy loading"), the
  hosting page, `diagnostics-reference.md` for the runtime errors.

## Slices

This ADR landed after #87 (the internal messages of `LazyInitializationException`) and #88 (the
`SetReadOnly` members it accepts as no-ops), without adding a tracker mode to ADR-0032.

1. **Reference tests and the write seam.** The NHibernate reference tests of the test plan;
   `EntityWriter` extracted from the tracker and composed by it, the `WriteSource` base,
   `PendingWrite.Source`, the cursor type parameter on the write executions (the class-level
   `WriteExecution<TWrites>`) and `IWriteTarget.BeforeSend`, with no behaviour change, proved by the
   existing flush tests and write allocation tests. **Implemented**; the benchmarks
   (`*InsertMany*`, `*UpdateMany*`, `*LoadModifyFlush*`) are the coordinator's to run.
2. **The session and its single writes.** **Implemented** (see *Built in slice 2* in Decision 4).
   `IStatelessSession`, `StatelessSession`,
   `SessionFactory.OpenStatelessSession` (three overloads) and `SessionBuilder.OpenStatelessSession`;
   `StatelessWrites` over `EntityWriter`; `Insert`, `Update` (`EntityStatements.FullUpdate`),
   `Delete`; transactions with the three-valued
   `ITransactionOwner` outcome; the failure table; tenancy; the key-owning refusal; unit tests.
3. **Reads.** **Implemented** (see *Built in slice 3* in Decision 5). `Get` (with locks),
   `Refresh`, `Query`, `CreateSQLQuery`, the `SqlQueryHandler` constructor and `ExecutionFor` on
   `IQueryOrigin`; `EntityReader`, the untracked reader and `UntrackedRows`, `IEntityRowsSource`
   creating the typed native entity query, `StatelessRowReader`, `StatelessCriteriaCommands`, and
   by-identifier reads; `StatelessCollectionLoader` and its message; `UniqueEntity` identifier
   matching via `IEntityRows.IsSameEntity`; the reference fetch over the untracked reader and the
   collection fetch refusal; unit tests.
4. **Multiple writes.** **Implemented** (see *Built in slice 4* in Decision 4). `InsertMultiple`,
   `UpdateMultiple`, `DeleteMultiple` and their async forms over the seam of slice 1; unit tests per
   `WriteBatching`; two PostgreSQL scenarios (an import of parents then children, and an update with a
   stale row in the middle).
5. **Hosting.** **Implemented** (see *Built in slice 5* in Decision 6). The regression tests of
   pre-holder scoped `ISession` tenant resolution, followed by the scoped registration and the
   per-scope tenant holder (caching the resolved tenant, never a failure), which `ISession` now reads
   too; hosting tests including `ISession` and `IStatelessSession` in the same scope in both orders
   with one tenant and a single `ResolveTenant` call.
6. **Proof and documentation.** **Implemented** (see *Built in slice 6* in Decision 4). The
   PostgreSQL scenarios (JIT and AOT), the allocation tests, the benchmark classes (measured in
   [benchmark note 0019](../benchmarks/0019-stateless-session.md)), the guide pages, and
   specification §8 item 5 marked as implemented here.
7. **Follow-up (`#140` for `#139`, 2026-12-17).** **Implemented** (Decisions 4, 5, and 9 above): criteria
   collection `Fetch` reusing `CollectionFetch<TChild>` over `ICollectionFetchSource` and
   `StatelessCollectionSource` to return loaded read-only bags via `StatelessCollectionLoader`
   (`NotSupportedException` enforced by `CollectionLoader.ThrowIfReadOnly`), `ISession` hand-off
   documented and tested, and `…Multiple` accepting
   `IEnumerable<TEntity>` with single enumeration, zero-overhead counted fast paths, and entity-type
   refusal checked before enumerating empty sequences.
8. **Single-statement `UpdateMultiple` via column arrays (`#142`, 2026-12-21).** **Implemented**
   (Decision 4 above): `IColumnArrayUpdateDialect`, `ColumnArrayUpdateColumn`,
   `ColumnArrayUpdateStatement`, `PostgreSqlDialect` `unnest(...) WITH ORDINALITY ... RETURNING`,
   `IColumnArrayBinder`, `ColumnSliceRentals`, `ColumnSliceLease`, `NpgsqlParameterBinder` slice
   binding, `IEntityPersistence` `static virtual` slice members emitted by `PersistenceEmitter`,
   `ColumnArrayUpdateExecution` with per-entity, per-`DbDataSource` fallback memoization and
   `SessionObservation.Cancel()`, `StatelessWriteVerification` `ExpectedUpdates = 1`, unit tests,
   allocation pin, and PG 18 JIT/AOT scenarios.
