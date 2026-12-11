# ADR-0033: A stateless session for bulk work

- **Status:** Proposed (design only; nothing is implemented). Every decision below is the
  designer's recommended default and is open for the owner (see *Open questions for the owner*).
- **Date:** 2026-12-11
- **Issue:** [#89](https://github.com/danfma/torpor/issues/89) (milestone MVP 2, "Session
  usability").
- **Depends on:** [#87](https://github.com/danfma/torpor/issues/87) (ADR-0031, `Evict`, `Clear`,
  `Contains`, on `feat/session-evict`: the detached state of a persistent bag and the internal
  message of `LazyInitializationException` it adds) and [#88](https://github.com/danfma/torpor/issues/88)
  (ADR-0032, read-only entities: the `Untracked` mode of its Decision 3). This ADR is implemented
  after both land.
- **Diagnostics:** TORP0140 to TORP0144 are reserved for this ADR (Decision 9); none is used by
  its first version.
- **Builds on:** ADR-0006 (query runtime, transactions, the statement guard), ADR-0009 and
  ADR-0019 (collections, key-owning collections), ADR-0010 and ADR-0016 (versions, checked rows,
  `xmin`), ADR-0012 (hosting), ADR-0013 (tenancy), ADR-0017 (fetch), ADR-0018 (supplied
  connection), ADR-0020 (pessimistic locks), ADR-0022 (explicit `Reference<T, TId>`), ADR-0023
  (`SessionContext`, `[Sql]`, `EntityRefresh`), ADR-0028 (observability), ADR-0031, ADR-0032.
- **Evidence:** the code at `bbc22b4` (`origin/feat/session-modes-adr`, which is `3f5fe01` on
  `origin/main` plus ADR-0032): `src/Torpor/Sessions/{ISession,Session,SessionFactory,SessionBuilder,
  IEntityPersistence,EntityStatements,ISessionTransaction,SessionState,ObjectNotFoundException,
  LazyInitializationException,StaleObjectStateException}.cs`,
  `src/Torpor/Sessions/Tracking/{EntityTracker,EntityEntryTable,EntityOwnership,PendingWrite,
  PendingWriteCursor,WriteKindExtensions}.cs`,
  `src/Torpor/Sessions/Writes/{WriteExecution,WriteExecutionFactory,AutocommitStatement,
  AutocommitOutcome,IWriteTarget,FlushProfile}.cs`,
  `src/Torpor/Sessions/Transactions/{SessionTransaction,ITransactionOwner,IUserTransaction}.cs`,
  `src/Torpor/Sessions/Loading/{AssociationLoaders,ReferenceFetch,CollectionFetchOfT}.cs`,
  `src/Torpor/Sessions/Collections/{PersistentBag,CollectionLoader}.cs`,
  `src/Torpor/Sessions/Queries/{SqlQueryHandler,PreparedSqlQuery,IQueryOrigin,UnflushedOrigin,
  EntityQueryRun}.cs`, `src/Torpor/Sessions/Queries/Criteria/ICriteria.cs`,
  `src/Torpor/Sessions/Locking/LockTransactionRule.cs`, `src/Torpor/Sql/Syntax/EntityStatementSyntax.cs`,
  `src/Torpor.Hosting/TorporServiceCollectionExtensions.cs`, `src/Torpor/Diagnostics/*`; ADR-0031 as
  committed on `origin/feat/session-evict` (`41aba5a`); `docs/specification.md` §8 item 5.
  NHibernate and Hibernate behaviour quoted below is from their documentation and from memory of
  their source, not observed: each item marked **to pin** is asserted by a reference test against
  NHibernate 5.7.1 in slice 1 before the decision or deviation it supports is built, and each item
  marked **to verify** is checked against the named source before the ADR is accepted. The
  phrases quoted as "documented" (no cascade, collections ignored, data aliasing) are from the
  stateless-session section of NHibernate's batch-processing chapter, which repeats Hibernate's;
  their exact wording is **to verify**.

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
track, whose lazy associations are not loaded. It leaves three questions open for this ADR:

- the API shape (a separate `IStatelessSession` from `SessionFactory`, as in NHibernate);
- whether explicit batching is offered on top of immediate execution;
- how lazy references behave on detached entities.

What Torpor already has that a stateless session reuses, with no generated-code change:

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

    // Decision 4
    void InsertMultiple<TEntity>(IReadOnlyCollection<TEntity> entities) where TEntity : class;
    ValueTask InsertMultipleAsync<TEntity>(IReadOnlyCollection<TEntity> entities,
        CancellationToken cancellationToken = default) where TEntity : class;
    void UpdateMultiple<TEntity>(IReadOnlyCollection<TEntity> entities) where TEntity : class;
    ValueTask UpdateMultipleAsync<TEntity>(IReadOnlyCollection<TEntity> entities,
        CancellationToken cancellationToken = default) where TEntity : class;
    void DeleteMultiple<TEntity>(IReadOnlyCollection<TEntity> entities) where TEntity : class;
    ValueTask DeleteMultipleAsync<TEntity>(IReadOnlyCollection<TEntity> entities,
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
  as `ISession.Get` does). `Insert` returns nothing: NHibernate's returns the identifier it
  generated (**to verify**), and Torpor's identifiers are assigned by the application.
- **Writes have an async form** because, unlike `ISession.Add` and `Delete`, each one is a round
  trip. The async methods follow `ISession`'s rule: usage errors (a disposed or faulted session,
  an unmapped type, a call while a statement of the session reads) throw from the call; every
  other failure faults the returned task; a cancelled token returns a cancelled task and sends
  nothing.
- **`Refresh`** re-reads the entity's row into the instance (NHibernate has `Refresh(object)` and
  `Refresh(object, LockMode)`, **to verify**): `SelectById` (or `SelectByIdLocked`) by
  `IdOf(entity)`, then the generated `IEntityPersistence.Refresh`, which overwrites every member
  but the key and makes a loaded reference forget its target (`EntityRefresh.Full`'s contract,
  ADR-0023 Amendment 2). Collections are not touched. A missing or invisible row throws
  `ObjectNotFoundException` (Decision 9). It is how a job re-reads an instance after a
  `StaleObjectStateException` without a second instance.
- **Reads** are `Get` (with an optional `LockMode`), `Query<TEntity>()` returning the same
  `ICriteria<TEntity>`, and native SQL through the same `CreateSQLQuery` and hidden
  `PrepareSQLQuery` seam, so a decorator forwards both exactly as for `ISession`. The interpolated
  handler gains a second public constructor, `SqlQueryHandler(int, int, IStatelessSession)`: the
  compiler passes the receiver of `[InterpolatedStringHandlerArgument("")]` and picks the
  constructor by its type (today the only one takes `ISession`,
  `src/Torpor/Sessions/Queries/SqlQueryHandler.cs`).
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
- **Implementation shape:** an internal sealed `StatelessSession` beside `Session`, built from the
  same parts (`SessionOwnership.Connect`, `SessionConnection`, `ImplicitTransaction`,
  `AutocommitOutcome`, `WriteExecutionFactory`, the provider's binder, `EntityTrackers` for
  statements, loaders and column maps, used only in the `Untracked` mode of Decision 5) and
  implementing the internal query seams (`IQueryOrigin`, `IEntityRowsSource`, `IRowReaderSource`,
  `IUserTransactionSource`, `ITransactionOwner`, `IWriteTarget`). It holds no per-entity state.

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
keeps the two interfaces unrelated, apart from `IDisposable` (**to verify**). The query seam the
two share is internal (`IQueryOrigin`), which is where the sharing belongs.

## Decision 2: writes run at once, with no snapshot and no cascade

Each write is one statement sent before the call returns, through the write executions of
Decision 4 (one write: `AutocommitStatement` outside a transaction, `StatementsInTransaction`
inside one).

**`Insert(entity)`**

1. The tenant is admitted as `ISession.Add` admits it (ADR-0013, Decision 4): `EnsureTenant` with
   `TenantAssignment.AcceptUnset`, then `FillTenant`; an entity, or a loaded reference target, of
   another tenant throws `TenantMismatchException` before any SQL and is left as it was.
2. `BindInsert` binds every mapped column in shape order (the generated version excluded, ADR-0016),
   into `EntityStatements.Insert`.
3. A generated version comes back through `RETURNING` and is stored with `AcceptGeneratedVersion`
   once the statement succeeded. A counter version is inserted as the instance holds it.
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
   that never existed (NHibernate: **to pin**). The instance is left as it was.
5. After the statement succeeded, a counter version is advanced in memory (`AdvanceVersion`) and a
   generated one is stored (`AcceptGeneratedVersion`), so the next `Update` of the same instance
   checks the value the row now holds. NHibernate sets the next version on the instance before the
   statement runs (**to pin**), which leaves a failed update's instance one version ahead
   (Deviation 2).
6. An entity whose shape has no updatable column and no version (only key and tenant columns)
   cannot be updated: `InvalidOperationException` naming the entity, before any SQL. A versioned
   one sends the version-only update, as ADR-0024's guard does.
7. Collections are ignored; references are written as in `Insert`.

**`Delete(entity)`**

1. The tenant is filled or verified as in `Update`.
2. `BindId(IdOf(entity))`, then `BindVersion` for a versioned entity, then the tenant, into
   `EntityStatements.Delete`. No row is read first.
3. **0 rows throws `StaleObjectStateException`**, versioned or not (ADR-0019, Decision 6; NHibernate
   for an unversioned delete: **to pin**).
4. **No cascade of any kind.** Children are neither loaded nor deleted, orphans are not looked for.
   A parent whose children still reference it fails at the database (the foreign key), unless the
   schema itself cascades (`ON DELETE CASCADE`), which is the database's business.

**Key-owning collections (ADR-0019).** The child of a collection that owns its key column carries
no member for that column: the key is appended to its `INSERT` from the owner's link
(`EntityTracker.BindOwnerKey`, `OwnerLinks.TryBind`), which only a unit of work holds. A stateless
session cannot know it, so **`Insert` of such a child is refused** with `InvalidOperationException`
naming the child and the owner's collection, before any SQL. Inserting the row with a `NULL` key
(what NHibernate's stateless session would do if it ignores the collection, **to pin**) would
either fail on a `NOT NULL` column or write an orphan that no owner loads. `Update` and `Delete` of
such a child are allowed: neither writes the owner key column (`EntityStatementSyntax.Update` sets
mapped columns only; the delete is by the child's key). An overload that names the owner,
`Insert(child, owner, association)`, would make the insert possible (open question 5).

**Rejected: an `Update` of the changed columns only**, from a snapshot the stateless session would
capture at `Get`. It is exactly the state this session exists not to keep, and an instance the job
built itself (the common ETL case) has no snapshot anyway. Writing every column is what NHibernate
does (**to verify**: `StatelessSessionImpl.Update` passes no dirty fields) and what specification
§8 item 5 states.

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
| A usage error (unmapped type, disposed, guard, null argument, a refusal of Decision 2) | session `Open` | `Open`, transaction committable | `Open` |
| A client-side failure before the statement is sent (binding, a converter) | `Open`, nothing sent | `Open`, transaction committable | `Open` |
| The server rejected the statement and the connection is open (`IFailureClassifier`), a write | `Open`: nothing applied, the instance unchanged | transaction rollback-only | session `Faulted` (ADR-0018, Decision 5) |
| `StaleObjectStateException` (0 rows) | `Open`, instance unchanged | transaction rollback-only | session `Faulted` |
| A write whose outcome is unknown (lost connection, client timeout or cancellation after sending, a classifier that throws), or that applied and returned no generated version (ADR-0016) | session `Faulted` | transaction rollback-only | session `Faulted` |
| A failed driver call of a read | `Open` | transaction rollback-only | session `Faulted` |
| A failed commit (unknown outcome) or a failed rollback | not applicable | session `Faulted` | not applicable |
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
- **One rule for rollback-only.** Every failure inside the session's own transaction makes it
  rollback-only, a `StaleObjectStateException` included, as for `ISession`'s flush, `Lock` and
  locked reads (`LockTransactionRule.FailTransaction`). A stale single write has applied nothing
  and PostgreSQL has not aborted the transaction, so leaving it committable is defensible; it is
  not recommended, because a multiple call's stale write comes after writes that did apply, and two
  rules for one exception are a trap.
- **Implementation:** `ITransactionOwner.TransactionEnded(transaction, committed)` cannot tell an
  explicit rollback from a failed commit or rollback (both report `committed: false`,
  `SessionTransaction.End`); it gains a three-valued outcome (committed, rolled back, unknown), and
  `Session` keeps discarding on the last two.

## Decision 4: batching, explicit and immediate

**Recommended: single writes are immediate, and three explicit calls send many rows of one type at
once: `InsertMultiple`, `UpdateMultiple` and `DeleteMultiple`** (and their async forms), each taking
an `IReadOnlyCollection<TEntity>`. Each is still immediate: the statements are sent before the call
returns, and nothing is pending afterwards.

- **What is sent.** Every element is prepared exactly as its single write (Decision 2), in the
  collection's order, and the statements go through the execution `WriteExecutionFactory` picks
  for that many writes:

  | Call | Outside a transaction | Inside a transaction |
  | --- | --- | --- |
  | one element | `AutocommitStatement` | `StatementsInTransaction` |
  | `InsertMultiple`, two or more | `AtomicBatch` (Npgsql), or the implicit transaction | `BatchInTransaction` |
  | `UpdateMultiple`, `DeleteMultiple`, two or more | `BatchInTransaction` in the implicit transaction: a checked write's 0 rows must undo the others (`FlushProfile.HasCheckedWrite`) | `BatchInTransaction` |
  | any, provider without batches (`WriteBatching.None`) | `StatementsInTransaction` in the implicit transaction | `StatementsInTransaction` |

- **All or nothing outside a transaction**, in memory too: versions are advanced and generated ones
  stored only after the whole call succeeded, as a flush accepts its writes. A failure leaves every
  instance as it was; the outcome rules of Decision 3 apply to the call as a whole.
- **One batch per call.** The flush sends all its writes in one `DbBatch` today (`WriteExecution.Fill`
  has no chunk size), and Npgsql takes thousands of statements in one batch. A chunk size (a
  parameter, or Hibernate's JDBC batch size) is open question 2; chunks would need the implicit
  transaction outside a user's transaction to stay all-or-nothing.
- **An empty collection** does nothing and opens no connection. A `null` element throws
  `ArgumentException` before anything is prepared. The same instance twice is not detected: two
  inserts fail on the key, two updates of a versioned entity fail stale, and the call is undone.
- **One type per call.** A mixed import calls `InsertMultiple` once per type, parents first.
- **Observed as one statement** (ADR-0028): a batch is one `torpor.statement` activity with
  `db.operation.batch.size`, and one log event per statement of the batch.

**The write executions need a seam (a refactor, no behaviour change).** They are typed on the
flush today: `WriteExecution.Execute(IWriteTarget, ref PendingWriteCursor, in PendingWrite)`, and a
`PendingWrite` is an entry index in an `EntityTracker` (`PendingWrite(Tracker, Index, Kind,
Changes)`), which a stateless write does not have. Slice 1 extracts what the executions call on a
write (`PrepareWrite`, `ReturnsVersion`, `VerifyAffected`, `VerifyReturnedVersion`) into an
internal `WriteSource` base that `EntityTracker` derives from, and makes the cursor a struct type
parameter (`TWrites : struct, IPendingWrites`), so the flush stays allocation-free and a stateless
call supplies a cursor over its own collection. The stateless source of each entity type lives in
the generic tracker, which already has `TPersistence` in scope, so binding needs no reflection.

**Rejected: NHibernate's `SetBatchSize`** (deferred batching: statements are queued and sent when
the batch is full, or at some later point, **to pin**: when NHibernate 5.7.1's stateless session
sends a partial batch). It brings back pending work and a flush point the caller does not see: a
`Get` after an `Insert` may not find the row, a failure surfaces on an unrelated later call, and
"each write runs immediately" (specification §8 item 5) no longer holds.

**Rejected: no batching in the first version.** A job could open a transaction and call `Insert` in
a loop, but that is one round trip per row; a bulk API that is slower than `ISession.Add` plus
`Flush` (one batch) defeats its purpose. Hibernate ORM 7 settled on the same three calls
(`StatelessSession.insertMultiple`, `updateMultiple`, `deleteMultiple`, **to verify** against its
Javadoc).

## Decision 5: reads are untracked

**Rows are hydrated with the `Untracked` mode of ADR-0032, Decision 3**: `VerifyRow`, `ReadId`,
`Hydrate`, `AttachLoaders` with the stateless session's loaders, and nothing appended. No entry, no
snapshot, no identity map, no staging. Consequences:

- **Two reads of one row give two instances** (NHibernate's "data aliasing", documented). A job
  that updates both writes twice; the second update of a versioned entity fails stale.
- **Every `Get` queries.** There is no cache to hit; a missing or invisible row gives `null`.
- **`ISession` and `IStatelessSession` never share instances.** An instance read by a stateless
  session and handed to `ISession.Add` is a new entity there (an `INSERT` that fails on the key
  while the row exists); handed to `ISession.Delete` it is deleted by identifier (ADR-0007). This is
  ADR-0031's table for an evicted instance, unchanged.

**References** stay as hydrated: `Unloaded(key)` for a non-null foreign key, `null` otherwise.
ADR-0022 already makes this safe: reading the field never queries and never throws, the key is
always readable, and there is nothing to load lazily, so nothing can fail after the session is
gone. To get the target, the job calls `Get` with the key, or fetches the reference in its query.
NHibernate returns an uninitialized proxy whose first access throws (**to pin**); Torpor's answer
to spec question 3 is that a detached reference is the explicit `Unloaded(key)` state.

**Collections** get a detached bag: a `PersistentBag` whose loader belongs to no session that can
load it. **Recommended: its first read throws `LazyInitializationException`**, with a message that
names the stateless session ("…was read by a stateless session, which never loads collections:
read the children with a query of their own"), using the internal message ADR-0031 adds for evicted
bags. `LazyCollections.IsInitialized` answers `false`. `Add` on it throws too (it cannot queue for
a session that will never write it). Rejected: an empty bag that accepts reads. It would answer
"this order has no lines" for an order that has some, and an `ISession` that later receives the
instance (through `Add` or `Delete`) would rebind that empty, apparently initialized list as the
truth (ADR-0009, Decision 2). The recommended bag is uninitialized, and a bag of another session
keeps that state when an `ISession` rebinds it (`PersistentBag.Rebound`), so there it simply loads.
NHibernate documents that "collections are ignored by a stateless
session"; what reading one does is **to pin**.

**Fetch.** `ICriteria.Fetch` of a **many-to-one reference** is allowed and is the way to read a
graph: after the root rows, one statement reads the distinct keys (`ReferenceFetch`), the targets
are hydrated untracked, and each owner's field becomes `Loaded(target)`. Within that one call, one
target instance answers each distinct key, so two orders of one customer share the customer
instance; a second call reads new instances. `Fetch` of a **collection** is refused by `Fetch`
itself, with `InvalidOperationException`, for the first version: the collection fetch fills bags
of the session's loaders and stitches children through tracked owners (`CollectionFetch<TChild>`,
`ICollectionSource.FetchChildren`), and a filled bag in an entity whose collection changes are never
written invites the wrong expectation. Allowing it (a filled detached bag) is open question 4.

**Native SQL.** `CreateSQLQuery(...).AddEntity<T>()` hydrates untracked; an `AddEntity(EntityRefresh)`
value is accepted and has no effect, since no tracked instance exists to refresh. Projections,
scalars and `ExecuteUpdate` behave as in `ISession`, except that nothing is ever flushed before
them: the stateless origin always answers `ExecuteOnly` (`IQueryOrigin.ExecutionFor`, as
`UnflushedOrigin` does for lazy loads). `ICriteria.SetReadOnly` and `ISQLQuery<T>.SetReadOnly`
(ADR-0032) are accepted and have no effect: nothing a stateless session reads is ever written by
it.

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
- **One tenant per scope.** Today the scoped `ISession` registration calls the resolver when it
  opens the session (`TorporServiceCollectionExtensions`). With two session types, the tenant is
  resolved once per scope into an internal scoped holder that both registrations read, so the two
  sessions of a scope can never see two tenants.

**Alternative: no registration.** A job resolves `SessionFactory` and opens a stateless session
itself, owning its disposal, as `AddTorpor`'s remarks already advise for global sessions. It keeps
the container's surface minimal, but every tenant-aware job then repeats the scope's tenant
resolution by hand (open question 6).

## Decision 7: `SessionContext` and `[Sql]`

**Out of scope for the first version.** A generated context (ADR-0023) wraps an `ISession`: its
repositories' `Add` and `Delete` mark entities, its `[Sql]` and signature queries return tracked
entities, its `Flush` and transactions are the unit of work's. None of that maps onto a stateless
session without a second generated surface (a stateless repository with `Insert`, `Update`,
`Delete`, and queries that return untracked entities). A stateless job uses the session directly.
Whether the generator should emit a stateless context, from the same `[Aggregate]` list or a new
attribute, is open question 7; TORP0140 to TORP0144 are held for its diagnostics.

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
  (`torpor.session.kind = stateless`) is open question 8. Not recommended for the first version:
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
| Reading, or adding to, a collection of an entity it read | `LazyInitializationException` | "Could not load the {Child} collection '{collection}' of {Owner} '{id}': it was read by a stateless session, which never loads collections. Read the children with a query of their own." |
| `Fetch` of a collection on its criteria | `InvalidOperationException` | "A stateless session does not fetch collections: '{Owner}.{collection}'. Fetch references only, and read the children with a query of their own." |
| `Get` or `Refresh` with `LockMode.Force` | `InvalidOperationException` | "LockMode.Force increments the version of an entity a session tracks; a stateless session tracks none. Update the entity instead." |
| A lock without a transaction of the session | `InvalidOperationException` | `LockTransactionRule`'s existing message |
| `Refresh` of a missing or invisible row | `ObjectNotFoundException` | a new internal message: "No '{Entity}' with identifier '{id}' exists, or it is not visible to this session: it cannot be refreshed." (today's text speaks of a dangling reference) |
| 0 rows on `Update` or `Delete` | `StaleObjectStateException` | the existing message |
| A tenant set to another tenant | `TenantMismatchException` | the existing messages, with the operations `insert` and `update` added to `TenantOperations` (`delete` exists) |
| Any call on a faulted session | `InvalidOperationException` | "The stateless session must be discarded: a write's outcome is unknown, or its transaction ended with an unknown outcome. Dispose it and open a new one." |
| Unmapped entity, wrong `TId`, disposed session, a call while a statement reads, `BeginTransaction` refused | as `ISession` | the existing messages |

## Deviations from NHibernate

1. **`Insert` returns nothing** (NHibernate returns the generated identifier, **to verify**):
   Torpor's identifiers are assigned by the application.
2. **A version is advanced after the statement succeeds** (Decision 2, item 5). NHibernate sets the
   next version on the instance before it runs the update (**to pin**).
3. **Batching is explicit** (`InsertMultiple`, `UpdateMultiple`, `DeleteMultiple`); there is no
   `SetBatchSize` and no deferred statement (Decision 4).
4. **Every update and delete is checked**, versioned or not, and an update of a missing row throws
   `StaleObjectStateException` (**to pin**: NHibernate's unversioned stateless update and delete).
5. **`Insert` of a key-owning collection's child is refused** (**to pin**: what NHibernate writes
   into the key column of a unidirectional one-to-many child inserted statelessly).
6. **A detached reference is `Unloaded(key)`**, never a proxy that throws (**to pin**: NHibernate's
   stateless many-to-one).
7. **Reading a collection of a stateless entity throws `LazyInitializationException`** with a
   message of its own (**to pin**: NHibernate's exception and when it is thrown), and a collection
   fetch is refused (**to pin**: whether NHibernate initializes a collection fetched by a stateless
   criteria or `join fetch`).
8. **`Refresh` of a missing row throws `ObjectNotFoundException`** (**to pin**: NHibernate's
   `UnresolvableObjectException` or its subclass).
9. **A supplied connection needs its transaction** (ADR-0018): NHibernate's
   `OpenStatelessSession(DbConnection)` takes a connection alone (**to verify**).
10. **Only criteria and native SQL**; no HQL, `QueryOver` or LINQ, as for `ISession`.
11. **A scoped registration in hosting** (Decision 6); NHibernate has no container integration.

## Consequences

- A new public interface and new public members on `SessionFactory`, `SessionBuilder` and
  `SqlQueryHandler`; nothing existing changes shape, so no commit needs `!`.
  `ITransactionOwner`'s outcome, the write executions' seam and `EntityStatements.FullUpdate` are
  internal.
- The write executions are generalized over a write source and a cursor type (slice 1). That is the
  riskiest change of this ADR, because every flush runs through it; it lands as a refactor of its
  own, measured by the existing write allocation tests and benchmarks before anything uses it.
- A stateless `Update` writes every column: wider statements than `ISession`'s, and a `jsonb`
  document is serialized and sent on every update. That is the cost of having no snapshot, and the
  reason `ISession` stays the default for edits.
- Instances read statelessly are plain objects with a detached bag in each collection field; the
  bag throws on read. Code that walks an aggregate must fetch what it needs or query the children.
- Two session types in one scope means two connections; the guide's hosting page says when to use
  which.
- After a rollback the instances a stateless session wrote may hold versions the rows do not
  (Decision 3); the guide says to re-read them.

## Open questions for the owner

1. **API shape**: a separate `IStatelessSession` with no shared base (recommended, NHibernate's
   shape), or a shared read-only base interface for `Get`, `Query` and `CreateSQLQuery`?
2. **Batching**: explicit `InsertMultiple`, `UpdateMultiple`, `DeleteMultiple` sending one batch
   per call (recommended), the same with a chunk size, NHibernate's deferred `SetBatchSize`, or no
   batching in the first version?
3. **Collections of a stateless read**: a detached bag that throws `LazyInitializationException` on
   first read (recommended), or an empty bag?
4. **Collection fetch**: refused by `Fetch` (recommended for the first version), or allowed,
   filling a detached bag that never loads again and whose changes are never written?
5. **Key-owning children**: refuse their `Insert` (recommended), or add
   `Insert(child, owner, association)` that binds the owner's key from an owner the caller names?
6. **Hosting**: register `IStatelessSession` as scoped next to `ISession`, with one tenant per
   scope (recommended), or register nothing and let jobs open it from `SessionFactory`?
7. **Contexts**: no stateless `SessionContext` and no stateless `[Sql]` in the first version
   (recommended), or a generated stateless context from the same `[Aggregate]` list (TORP0140 to
   TORP0144 held for it)?
8. **Observability**: no session-kind tag (recommended), or `torpor.session.kind` on statement
   activities and log events?
9. **Rollback**: a stateless session stays `Open` after an explicit rollback (recommended), or is
   faulted like `ISession`, so a job cannot go on with instances whose versions the rollback undid?
10. **A stateless fetch of one association**: none in the first version (recommended: `Get` of the
    key, or a criteria with `Fetch`), or Hibernate 6's `StatelessSession.fetch(association)`
    (**to verify**) as `Initialize(owner, association)` on `IStatelessSession`, for references only?

## Test plan

- **NHibernate reference tests first** (`tests/Torpor.Reference.NHibernate/Stateless/`, PostgreSQL
  Testcontainers, NHibernate 5.7.1, the suite's recording driver), one test per item marked **to
  pin**: `Insert` sends its statement before any commit and returns the identifier; `Update` sets
  every column; a versioned `Update` increments the version, and when the instance holds the new
  value (before or after the statement, and after a stale failure); an update and a delete of a
  missing row, versioned and unversioned (exception type, and whether one is thrown); two `Get`s of
  one row give two instances; reading a lazy collection and a lazy many-to-one of a stateless
  entity (exception type and message); a criteria and an HQL `join fetch` of a collection;
  `Insert` of a parent with a cascading collection (children not inserted) and of a unidirectional
  one-to-many child (what its key column receives); `Refresh` of a missing row; `SetBatchSize` and
  when a partial batch is sent; the session's usability after a rollback.
- **Unit tests** (`tests/Torpor.Tests/Sessions/Stateless/`, the scripted driver of
  `tests/Torpor.Tests/Sessions/Fakes/`), sync and async for every call: the statement text and
  parameters of `Insert`, `Update` (every updatable column, version checked, tenant appended) and
  `Delete`; version advance and `xmin` acceptance only after success; 0 rows stale for update and
  delete, instance unchanged; the key-owning child refused; collections ignored on insert and
  update, no cascade on delete; the failure table of Decision 3 row by row (server error, stale,
  unknown outcome, client failure before send, failed commit, rollback), outside, inside and over a
  supplied transaction; the multiple calls' executions per `WriteBatching` and profile, empty and
  `null` elements, all-or-nothing in memory; `Get` twice gives two instances and two statements;
  `Refresh` with and without a lock; references hydrated `Unloaded`, a reference `Fetch` sharing one
  target per key within a call; a detached bag throwing on read and on `Add`,
  `LazyInitializationException`'s message; collection `Fetch` refused; native `AddEntity` with every
  `EntityRefresh` value; no flush before a criteria or native statement; locks need a transaction,
  `Force` refused; tenancy (row verification, fill on insert, foreign tenant refused on every
  write); opening through the factory and the builder with ADR-0018's validation order; the guard
  refusing a call from a converter; a counting persistence proving `Capture` and `Changes` are never
  called.
- **Hosting tests** (`tests/Torpor.Hosting.Tests`): the scoped registration, root-provider refusal,
  one tenant per scope shared with `ISession`, disposal by the scope.
- **PostgreSQL scenarios** (`tests/Torpor.Npgsql.Scenarios/Stateless/`), under JIT and as the Native
  AOT binary (`scripts/test-npgsql-aot.sh`): an import of parents then children with
  `InsertMultiple`; a paged read and `UpdateMultiple` of every row; a stale update between two
  sessions; an `xmin` entity inserted and updated statelessly; a tenant-scoped import; a stateless
  session over a supplied connection and transaction; a rollback and re-read.
- **Allocation tests** (`tests/Torpor.Allocations.Tests`, exact bytes, both target frameworks):
  `StatelessAllocationTests.ListAllocatesNoEntryPerRow`: `Query<Order>().List()` of N orders in a
  stateless session allocates the entities, their detached bags and the list, and no entry,
  snapshot or identity-map growth; it allocates less than the same list in an `ISession` by at
  least `N × sizeof(OrderSnapshot)`, and its bytes per row do not grow with N.
  `StatelessAllocationTests.InsertMultipleAllocatesNoEntry`: the bytes of `InsertMultiple` of N
  orders are the batch, its commands and parameters, compared with `Add` of N plus `Flush`.
  `StatelessAllocationTests.SingleInsertIsFlat`: N single inserts allocate N times one insert.
- **Benchmarks** (the coordinator runs them; this ADR runs none): `EndToEnd/StatelessInsertBenchmarks`
  and `EndToEnd/StatelessUpdateBenchmarks`, with N = 1000 and 10000 orders: `ISession` `Add` (or
  load and change) plus one `Flush` (baseline), stateless single writes in one transaction,
  stateless `InsertMultiple`/`UpdateMultiple`, and NHibernate's stateless session (one transaction,
  with and without `SetBatchSize`) through `Contenders/Hibernate/NHibernateOrderStore`. An
  `EndToEnd/StatelessListBenchmarks` reads N = 1000 orders: tracked, read-only (ADR-0032),
  stateless, DTO projection. Filters to run: `*StatelessInsert*`, `*StatelessUpdate*`,
  `*StatelessList*`; controls `*InsertMany*`, `*UpdateMany*`, `*LoadManyById*`.
- **Guide**: `sessions.md` (a section "Stateless sessions": when to use one, immediate writes,
  aliasing, rollback and re-read), `queries.md` (the table of query styles gains "stateless:
  untracked, no lazy collections"), the hosting page, `diagnostics-reference.md` for the runtime
  errors.

## Slices

This ADR lands after #87 (the detached bag state and its message) and #88 (the `Untracked` mode of
the materializer, ADR-0032 slice 1).

1. **Reference tests and the write seam.** The NHibernate reference tests of the test plan; the
   `WriteSource` base and the cursor type parameter in the write executions, with no behaviour
   change, proved by the existing flush tests, write allocation tests and a benchmark comparison
   (`*InsertMany*`, `*UpdateMany*`, `*LoadModifyFlush*`).
2. **The session and its single writes.** `IStatelessSession`, `StatelessSession`,
   `SessionFactory.OpenStatelessSession` (three overloads) and `SessionBuilder.OpenStatelessSession`;
   `Insert`, `Update` (`EntityStatements.FullUpdate`), `Delete`; transactions with the three-valued
   `ITransactionOwner` outcome; the failure table; tenancy; the key-owning refusal; unit tests.
3. **Reads.** `Get` (with locks), `Refresh`, `Query`, `CreateSQLQuery` and the `SqlQueryHandler`
   constructor; the `Untracked` mode through every read path; the detached bag and its message; the
   reference fetch and the collection fetch refusal; unit tests.
4. **Multiple writes.** `InsertMultiple`, `UpdateMultiple`, `DeleteMultiple` and their async forms
   over the seam of slice 1; unit tests per `WriteBatching`.
5. **Hosting.** The scoped registration and the per-scope tenant holder; hosting tests.
6. **Proof and documentation.** The PostgreSQL scenarios (JIT and AOT), the allocation tests, the
   benchmark classes (measured later by the coordinator), the guide pages, and specification §8
   item 5 marked as designed here.
