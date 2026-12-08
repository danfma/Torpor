# ADR-0020: Pessimistic locking (`LockMode`)

- **Status:** Proposed (awaiting the owner on the open questions; the recommended defaults are implementable).
- **Date:** 2026-12-08
- **Amends** [ADR-0006](0006-query-runtime-contract.md) (Decision 1: one more public AST statement and one more required `ISqlDialect` overload), [ADR-0011](0011-criteria-queries.md) (Decision 2: `ICriteria<T>` gains `SetLockMode`) and [ADR-0010](0010-optimistic-concurrency.md) (Open question 5, the `Lock` half). `ISession` and `ICriteria<T>` gain members and `ISqlDialect` a required overload: the commits are marked `!`.
- **Why now:** the owner (2026-12-08): "Precisamos de trava pessimista suportada também." The first user's requirement 5: `Get(id, LockMode.Upgrade)` of an entity **already tracked** goes to the database with `FOR UPDATE` and verifies the version (a changed `xmin` is a stale-object error) instead of returning the instance in memory without locking; a row invisible to row-level security returns null, as `Get` does.
- **Amended 2026-12-08** (owner decision, Amendment 1 at the end): `LockMode.UpgradeNoKey` (`FOR NO KEY UPDATE`) is part of the first implementation.
- **Evidence:** the code at `4b13012`: `src/Torpor/Sessions/{ISession,Session,EntityStatements}.cs`, `src/Torpor/Sessions/Queries/Criteria/{ICriteria,CriteriaDefinition,SelectShape,CriteriaRenderContext}.cs`, `src/Torpor/Sql/Syntax/{SelectStatement,ISqlDialect,EntityStatementSyntax}.cs`, `src/Torpor/Sessions/Tracking/EntityTracker.cs`, `src/Torpor/Sessions/Connections/OpenReaderGuard.cs`, ADR-0016 (`xmin` bound as `int4`). NHibernate 5.7.1 was **observed** with throwaway probes (not committed) in `tests/Torpor.Reference.NHibernate`, `postgres:18-alpine`, Npgsql 11.0.0, `PostgreSQL83Dialect`, a versioned entity (`int` `<version>`) and an unversioned one, statements recorded by a recording `NpgsqlDriver`, contention created by a second Npgsql connection holding `SELECT … FOR UPDATE` in an open transaction. Facts are marked **observed** (probe), **documented** or **reasoned**.

## Context

### NHibernate on PostgreSQL (observed)

- **L1. The dialect.** 5.7.1 has `PostgreSQLDialect`, `PostgreSQL81Dialect`, `PostgreSQL82Dialect` and `PostgreSQL83Dialect`, no newer one. For `PostgreSQL83Dialect`: `ForUpdateString` = ` for update`, `ForUpdateNowaitString` = ` for update nowait`; `GetForUpdateString(LockMode)`: `None`, `Read`, `Write` → empty; `Upgrade` → ` for update`; `UpgradeNoWait` and `Force` → ` for update nowait`. No member for `FOR SHARE`, `FOR NO KEY UPDATE` or `SKIP LOCKED`.
- **L2. `Get(id, mode)` of an entity not in the session.** `None`, `Read`: the plain select. `Upgrade`: `… where id = ? for update`. `UpgradeNoWait`, `Force`: `… for update nowait`. `Write`: `ArgumentOutOfRangeException` "Invalid lock mode for loading", no SQL. A missing id with `Upgrade`: `null` (the statement was sent).
- **L3. `Get(id, mode)` of an entity already loaded.** The same instance is returned and no entity select is sent. `None`, `Read`: no SQL. `Upgrade`: unversioned `select id from t where id = ? for update`; versioned `select id from t where id = ? and version = ? for update`. `UpgradeNoWait`: the same with `nowait`. `Force`, versioned: `update t set version = ? where id = ? and version = ?`.
- **L4. The row changed behind the session.** Versioned, `Upgrade`/`UpgradeNoWait`: `StaleObjectStateException` ("Row was updated or deleted by another transaction…"), and **the in-memory entity is not refreshed** (version 5 in memory, 6 in the database). Unversioned: no exception for any mode, state not refreshed.
- **L5. `session.Lock(entity, mode)`.** The same statements as L3. `Write`: `HibernateException` "Invalid lock mode for lock()". The row deleted behind: `None`/`Read` silent; `Upgrade`, `UpgradeNoWait`, `Force` throw `StaleObjectStateException` (unversioned too: the `select id … for update` found no row). Versioned `Force` bumps the in-memory version.
- **L6. Criteria.** `AddOrder(asc).SetFirstResult(5).SetMaxResults(10).SetLockMode(LockMode.Upgrade)` → `select … from t this_ order by this_.name asc limit :p0 offset :p1 for update of this_`; `UpgradeNoWait` → `… for update of this_ nowait`; `Read` → no clause; `SetLockMode("this", mode)` the same.
- **L7. No transaction.** `Get(id, Upgrade)` with no transaction begun is sent with `for update` (in autocommit, so the lock ends with the statement). Not refused.
- **L8. Contention.** `UpgradeNoWait` against a row locked elsewhere: `GenericADOException` "could not load an entity: …" with inner `PostgresException` `55P03` "could not obtain lock on row in relation …". `Upgrade` with `SET lock_timeout = '200ms'`: the same `GenericADOException`, inner `55P03` "canceling statement due to lock timeout". No `LockAcquisitionException` is thrown. `Get(id, Read)` does not block (plain select).
- **L9. Pending changes.** An entity modified in the session, then `Get(id, Upgrade)` of it: **no flush first**; the lock statement (`select id … [and version = ?] for update`) is sent, the entity's `UPDATE` follows at commit.

### Torpor today

`Get` returns a tracked instance from the identity map without I/O, `null` for a removed one, and on a miss runs `EntityStatements.SelectById` (`key = $1 [AND tenant = $2]`). Criteria render a `SelectStatement` (columns, `WHERE`, `ORDER BY`, parameterized `LIMIT`/`OFFSET`) through `ISqlDialect.Write(SelectStatement, …)`. Outside a user's transaction, query rows are staged and published on success; inside one they join the identity map as read (ADR-0006 Decision 9). Torpor never joins: every entity statement reads one table.

## Decision 1: the 80/20 subset and its spelling

```csharp
public enum LockMode { None, Upgrade, UpgradeNoWait, UpgradeNoKey }      // Torpor.Sessions

using var tx = session.BeginTransaction();                  // or a supplied session (ADR-0018)
var invoice = session.Get<Invoice, Guid>(id, LockMode.Upgrade);
await session.LockAsync(otherInvoice, LockMode.UpgradeNoWait, ct);
var page = await session.Query<Job>()
    .Where(JobColumns.State.Eq(JobState.Ready))
    .OrderBy(JobColumns.CreatedAt)
    .Take(10)
    .SetLockMode(LockMode.Upgrade)
    .ListAsync(ct);

var person = await session.GetAsync<Person, PersonId>(id, LockMode.UpgradeNoKey, ct);   // other transactions may still insert rows that reference it
```

- **`LockMode`**, NHibernate's name, as a public enum in `Torpor.Sessions` with the four values that have a meaning Torpor can deliver: `None` (no lock; the default), `Upgrade` (`FOR UPDATE`), `UpgradeNoWait` (`FOR UPDATE NOWAIT`) and `UpgradeNoKey` (`FOR NO KEY UPDATE`). An enum, not NHibernate's class of static instances: callers write `LockMode.Upgrade` either way, and an enum is a constant the criteria definition can hold and compare.
- **Not offered:** `Read` (on PostgreSQL NHibernate sends nothing for it, L1–L3: a no-op with a promising name), `Write` (NHibernate refuses it as an argument, L2, L5), `Force` (a version-only `UPDATE`; impossible for `xmin`, which the database owns, and a statement shape the counter version does not have, ADR-0010 Decision 5).
- **Entry points** (sync and async, as every session call):
  - `TEntity? Get<TEntity, TId>(TId id, LockMode lockMode)` and `ValueTask<TEntity?> GetAsync<TEntity, TId>(TId id, LockMode lockMode, CancellationToken = default)`;
  - `void Lock<TEntity>(TEntity entity, LockMode lockMode)` and `ValueTask LockAsync<TEntity>(TEntity entity, LockMode lockMode, CancellationToken = default)`;
  - `ICriteria<TEntity> SetLockMode(LockMode lockMode)` (NHibernate's name; immutable like every modifier, the last call wins).
  `LockMode.None` makes each of them exactly today's call (`Get`, a no-op, an unlocked criteria). An undefined value throws `ArgumentOutOfRangeException` before any I/O.
- **`UpgradeNoKey` is the one value NHibernate does not have** (D7; owner decision, 2026-12-08). It locks the row against every other writer and locker of its columns (`UPDATE`, `DELETE`, `FOR UPDATE`, `FOR NO KEY UPDATE`, `FOR SHARE`) but not against `FOR KEY SHARE`, the lock a foreign-key check takes: another transaction may insert a row that references the locked one, and waits under `Upgrade` (**documented**, PostgreSQL manual, "Explicit Locking", row-level locks and their conflict table; the slice's scenario pins both halves). It is the lock PostgreSQL itself takes for an `UPDATE` that changes no key column (**documented**, same page), so it is the right strength for "read the root, decide, then update it" when other transactions add children of their own. The first user's People module does exactly that with a person and its responsibility links. Everything this ADR says of `Upgrade` holds for it: the transaction rule, the three entry points, the statements and outcomes of Decisions 3 to 5, the failures of Decision 7; only the clause differs. The name keeps the `Upgrade` family's prefix, so the three locking values sort and read together.
- **No `UpgradeNoKeyNoWait` yet.** The syntax tree can express it (Decision 6: strength and waiting are separate axes) and the dialect renders it, but `LockMode` gains the value only when a model needs it: each public enum member is a promise.
- **Other PostgreSQL-only modes are later additions, not now** (Open question 1): `FOR SHARE`, `FOR KEY SHARE`, `SKIP LOCKED`. The first user's queue uses `SKIP LOCKED` in raw SQL; that stays raw SQL, because a skip-locked criteria returns a result that depends on other transactions and needs its own rules for paging and the identity map.

## Decision 2: a lock needs a transaction

- **The rule is "no user transaction, no lock"**, checked **first**, before the identity-map lookup and any I/O. A session without a user's transaction (today: an owned session with no `BeginTransaction`; a supplied session always has one, and if ADR-0018 Open question 1 ever allows a supplied connection without a transaction, the same rule refuses it): every locking call (`Get`/`GetAsync` with a mode other than `None`, `Lock`/`LockAsync`, a criteria with a lock mode at `List`/`UniqueResult`) throws `InvalidOperationException` before any I/O: "A pessimistic lock lasts until its transaction ends: begin a transaction (session.BeginTransaction) before locking." An implicit transaction does not count: it ends with the statement or the flush that began it.
- **Supplied session with its transaction (ADR-0018):** allowed; the supplied transaction is the session's user transaction for its whole life.
- `LockMode.None` is not a locking call: it is today's call, with no check.
- NHibernate sends the lock in autocommit (L7), where it is released before the caller sees the row: a silent no-op. Refusing it is a deviation (D2).
- Consequence: locked rows are never staged (staging exists only outside a user's transaction); they join the identity map as they are read.

## Decision 3: `Get` with a lock (requirement 5)

| Session state for the id | Statement | Result |
|---|---|---|
| Not tracked (a miss) | `SelectById` + the mode's clause (` FOR UPDATE`, ` FOR UPDATE NOWAIT` or ` FOR NO KEY UPDATE`; `FOR UPDATE` stands for any of them in this table): `SELECT <columns> FROM t WHERE key = $1 [AND tenant = $2] FOR UPDATE` | The row hydrated and tracked as by `Get`; **no row (absent or invisible to row-level security): `null`** (L2, requirement 5) |
| Tracked, loaded, versioned | `SELECT key FROM t WHERE key = $1 AND version = $2 [AND tenant = $3] FOR UPDATE [NOWAIT]` (L3's shape; `xmin` bound as `int4`, ADR-0016) | One row: the tracked instance, now locked. **No row: `StaleObjectStateException`** (version changed, row deleted, or row no longer visible) |
| Tracked, loaded, unversioned | `SELECT key FROM t WHERE key = $1 [AND tenant = $2] FOR UPDATE [NOWAIT]` | One row: the tracked instance, locked, state **not** compared or refreshed (L4). No row: `StaleObjectStateException` |
| Tracked, new (added, not flushed) | none | The instance. Its row does not exist yet; its future INSERT holds the row's lock until the transaction ends |
| Tracked, removed | none | `null`, as `Get` (ADR-0007) |

- **Where it lives.** `Session` delegates the table to a collaborator, **`PessimisticLocks`** (internal, `Torpor.Sessions`, beside `CollectionChildrenReader` and the cascade pass), which owns the transaction check, the identity-map case analysis and the statement choice; `Session` gains only the delegating members. The tracker gains one member, `PrepareLock(int index, RowLock rowLock, …)`, which binds exactly as a DELETE does (tracked key, then `BindVersion`, then the tenant: `RowCondition` adds the version only when the shape has one and `BindVersion` is empty for an unversioned entity, so there is no versioned/unversioned branch). Both statements run through `QueryCommand`, the I/O boundary whose failure reaction marks the user's transaction (Decision 7).
- **A miss that resolves to a tracked entity** (the row's key read back differs from the key asked, as `Load` already handles: a `citext` key, a case-only difference) gets the version check of Decision 5 before it is returned.
- **The version is verified, the state is not refreshed** (NHibernate parity, L4): on a mismatch the entity is left as it was and the exception names it; recovery is a new session, as after any stale write (ADR-0010 Decision 4). The version bound is the entity's in-memory version member (`BindVersion`, as a DELETE binds it); only the session writes that member, after a flush is accepted (ADR-0010 Decision 2, ADR-0016), so it is the version of the row the session last saw, whatever other changes are pending.
- **A tracked entity whose row is gone or invisible throws, it does not return `null`.** Requirement 5's "returns null, as `Get` does today" is honoured for the case `Get` has today, the miss. For a tracked entity `null` would leave the instance in the identity map (the next plain `Get` returns it) while telling the caller it does not exist; NHibernate's lock of a loaded entity throws `StaleObjectStateException` when its row is gone (L5, observed through `Lock`; `Get` takes the same statement, L3, so **reasoned** for `Get`). Open question 2 holds the alternative.
- **No flush before the lock** (L9), as a plain `Get` never flushes: pending changes of the entity stay pending and are written by the next flush, inside the same transaction, under the lock.
- **An altered identifier** (the entity's id changed in memory) is looked up by the identifier asked, as `Get` does; the tracked-entity statement binds the tracked key.
- **Tenancy (column model):** the statement carries the tenant predicate as `SelectById` does; a foreign row is a miss (`null`) or, for a tracked entity, stale. Row-level security behaves the same way (requirement 5).

## Decision 4: `Lock(entity, mode)`

- Same statement and outcomes as a tracked entity's locked `Get` (L5): versioned with the version predicate, unversioned without; no row is `StaleObjectStateException`.
- **The entity must be tracked by this session as loaded.** A new one is a no-op (Decision 3's reasoning). A removed one, or an instance the session does not track, throws `InvalidOperationException` ("Lock reattaches nothing: the entity is not tracked by this session"): NHibernate's `Lock` also reassociates a detached instance (**documented**), which Torpor does not do (D4).
- `LockMode.None` is a no-op with no check, whatever the entity (NHibernate's `None` on a loaded entity sends nothing, L5).

## Decision 5: criteria with a lock

- **Rendering.** The criteria's select, unchanged, followed by the mode's clause (`FOR UPDATE`, `FOR UPDATE NOWAIT` or `FOR NO KEY UPDATE`) after `LIMIT`/`OFFSET` (PostgreSQL's order; NHibernate's L6 text). No `OF <alias>`: Torpor's statements read one table.
- **Rows already tracked.** A returned row whose key the session tracks returns the tracked instance (never overwritten, ADR-0009 Decision 3), and **for a versioned type its version is compared** with the tracked one: a difference throws `StaleObjectStateException` after the reader closes, **before any fetch statement runs** and before the call returns, so a locked query never hands back a stale instance as if it were current. The row already carries the version column. The check is a **materializer strategy**, not a branch in `Materialize`: `SelectShape` picks a `VersionCheckedRows<…>` struct (beside `EntityRows<TEntity, OrderedColumns>`) when its definition has a lock, which records mismatches while reading and throws after the reader closes; unlocked queries keep today's materializer and pay nothing. Removed tracked entities are returned or skipped exactly as an unlocked criteria returns them. NHibernate's behaviour for this case was **not observed**; the rule is chosen for consistency with Decision 3.
- **Paging** applies before the lock (PostgreSQL locks the rows the statement returns). Paging without `OrderBy` stays nondeterministic (ADR-0011).
- **`Count`** ignores the lock, as it ignores ordering, paging and fetches (PostgreSQL refuses a row lock with an aggregate).
- **`Fetch`** (ADR-0017): the lock applies to the root rows only. The fetch statements (`fk = ANY($1)`) are not locked; a caller who needs the children locked locks them with their own criteria. NHibernate's join fetch would need `FOR UPDATE OF` the root alias; Torpor's second statement has no such problem.
- **Lazy and batched loads** triggered later are never locked.
- **`FlushMode.Auto`** flushes before a locked criteria as before any criteria; a locked `Get` never flushes.

## Decision 6: the AST and the dialect

- **New public statement `LockingSelectStatement`** (`Torpor.Sql.Syntax`, sealed): `static LockingSelectStatement Of(SelectStatement select, RowLock rowLock)`, `Select`, `RowLock`, `Accept`. **`RowLock`** is a public `readonly record struct RowLock(RowLockStrength Strength, RowLockWait Wait)` with two independent axes: `RowLockStrength { Update, NoKeyUpdate }` and `RowLockWait { Wait, NoWait }` (an unlocked statement is a plain `SelectStatement`, so there is no "none"). `LockMode` maps to it in one place (`Upgrade` → `(Update, Wait)`, `UpgradeNoWait` → `(Update, NoWait)`, `UpgradeNoKey` → `(NoKeyUpdate, Wait)`). Strength and waiting are separate in PostgreSQL's grammar (`FOR {UPDATE | NO KEY UPDATE | SHARE | KEY SHARE} [NOWAIT | SKIP LOCKED]`), so `NoKeyUpdate` is a value of one axis and a later `Share`, `KeyShare` or `SkipLocked` is one more, not a cross product of enum members. A dialect renders every combination of the two axes, the one `LockMode` does not name yet included (`(NoKeyUpdate, NoWait)`): `RowLock` is public and a caller of the syntax tree may build it. **New required overload `ISqlDialect.Write(LockingSelectStatement statement, SqlTextWriter writer)`** with no default (ADR-0006 Decision 1): a third-party dialect does not compile until it says how it locks. PostgreSQL writes the select through its existing overload, then the strength (` FOR UPDATE` or ` FOR NO KEY UPDATE`) and, for `NoWait`, ` NOWAIT`. `PublicSyntaxContractTests` and every test dialect and decorator gain it.
- **Why a wrapper and not a `Lock` property on `SelectStatement`:** a property would be ignored silently by a dialect whose `Write(SelectStatement)` predates it, and an unlocked statement that should have locked is a correctness bug no test of that dialect would see. The wrapper makes the lock impossible to drop at compile time and leaves `SelectStatement` and its factories unchanged.
- **Where the statements come from:** `EntityStatementSyntax` gains `VerifyLockedRow(RowLock)` (`SELECT key … WHERE key AND version AND tenant FOR UPDATE`, the predicates per shape) and `SelectByIdForUpdate(RowLock)`; `EntityStatements` renders each text **on first use** (`??=` per statement and mode), not in its constructor, so an entity never locked costs nothing at factory build. The lock mode is held by `CriteriaDefinition` and passed to the `SelectShape` it builds for every modifier; the shape's per-instance render cache needs no key change.

## Decision 7: failures

- **Lock wait failures surface as the driver's exception**, unchanged: Npgsql's `PostgresException` with `SqlState` `55P03` for `NOWAIT` and for `lock_timeout` (L8). Torpor surfaces server errors unwrapped everywhere else (its one translation, ADR-0017 Decision 7, is a client-side configuration error: a data source that cannot bind arrays), and NHibernate's PostgreSQL dialect does not produce a `LockAcquisitionException` either (L8). Open question 3.
- **The session after a failure** follows the existing read rules: a failed driver call of a query inside a user's transaction marks it rollback-only (owned) or discards the session (supplied, ADR-0018 Decision 5); PostgreSQL has aborted the transaction anyway (`55P03` is an error). A `StaleObjectStateException` from Decision 3 or 5 follows the stale-write rule of ADR-0010 Decision 4 and ADR-0018 Decision 5: the user's transaction is told it failed inside (`IUserTransaction.FailedInside()`: rollback-only for an owned session, discard for a supplied one). Nothing was written and PostgreSQL's transaction is healthy, but the session now holds an instance it knows is stale, so the unit of work must restart either way; one rule for every stale outcome is simpler than a read-only exception to it.
- **`OpenReaderGuard`** applies as to any statement: a locking call while another statement of the session reads is refused.
- **Deadlocks** (`40P01`) surface as the driver's exception, as for any statement.
- **Not offered:** `Get(id, association, LockMode)`; a locked fetch is a criteria by id with `Fetch` and `SetLockMode`.

## Decision 8: diagnostics

None. `LockMode` is a run-time argument and the generator sees no mapping change. A lock outside a transaction is a run-time state (Decision 2), not a build-time fact.

## Decision 9: implementation slices, in order, with their tests

Each test is written first and seen failing; sync and async for every entry point; mutation checks per `tasks/lessons.md`.

1. **Syntax and dialect (`feat(sql)!`).** `LockingSelectStatement`, `RowLock`, the overload; golden PostgreSQL texts: a select by id with each mode and with each of the four `RowLock` combinations (`FOR UPDATE`, `FOR UPDATE NOWAIT`, `FOR NO KEY UPDATE`, `FOR NO KEY UPDATE NOWAIT`), with a tenant predicate, with a schema-qualified table; a criteria-shaped select with `ORDER BY … LIMIT $n OFFSET $m FOR UPDATE`; the lock-by-id statement with a counter version and with `xmin`. An external dialect missing the overload does not compile (existing contract test pattern). Mutations: (1) render `Update` as nothing → golden tests fail; (2) render `NoKeyUpdate` as `FOR UPDATE` → the no-key golden test fails.
2a. **`Get` and `Lock` with a mode (`feat(sessions)!`).** `LockMode`, `PessimisticLocks`, `PrepareLock`, `Get`/`GetAsync` with a mode, `Lock`/`LockAsync`. Fake database: every row of Decision 3's table, for `Upgrade` and for `UpgradeNoKey` (statement text and parameters; `null` on a miss with no row; `StaleObjectStateException` for a tracked entity with no row, versioned and unversioned; no command for a new or removed entity; no flush with a pending change); the transaction check runs before the identity-map lookup (a new entity in a session with no transaction is refused too); a supplied session accepts; `LockMode.None` sends exactly today's commands and `Lock(untracked, None)` does nothing; an undefined value throws; `Lock` of an untracked or removed entity throws; an altered identifier binds the tracked key; `xmin` bound as `int4` in the verify statement; a tenant-column tracked entity whose row became invisible is stale; a miss resolving to a tracked entry with another version is stale; a pre-cancelled token sends nothing; a driver failure inside an explicit transaction makes it rollback-only, inside a supplied one discards; a stale lock makes the owned transaction rollback-only (then `Get` hits memory, `Commit` throws) and discards a supplied session. Mutations: (1) return the tracked instance without the statement → the requirement-5 test fails; (2) drop the version predicate → the stale test fails; (3) drop the transaction check → the refusal test fails.
2b. **Criteria (`feat(queries)!`).** `SetLockMode`, `VersionCheckedRows`. A locked criteria with paging renders the clause last; two definitions differing only by lock mode render different texts (a cache mutation: share the shape → fails); `SetLockMode(None)` after `Upgrade` renders the plain text; `UniqueResult` locks; a tracked row with another version throws after the reader closed and no fetch statement is sent; an untracked row is tracked; `Count` with a lock sends no clause; `Fetch` with a lock locks only the parents' statement; an unlocked criteria uses today's materializer.
3. **PostgreSQL scenarios, JIT and Native AOT** (shared scenario set, two connections): session A locks a row with `Get(id, Upgrade)`; connection B's `UPDATE` with `lock_timeout` set fails with `55P03` until A commits, then succeeds; `UpgradeNoWait` against a row B holds fails at once with `55P03` and A's owned transaction is rollback-only; a tracked versioned entity (counter and `xmin`) changed and committed by B, then `Get(id, Upgrade)` in A throws `StaleObjectStateException` and the entity keeps its old state; a locked criteria page (`Take(2)`, ordered) blocks B's update of a returned row and not of a row outside the page; **the two strengths against a foreign key** (a parent and a child table with a foreign key, `lock_timeout` set on B): A holds the parent with `Get(id, UpgradeNoKey)` and B's `INSERT` of a child referencing it succeeds at once, while B's `UPDATE` of the parent fails with `55P03`; A holds it with `Get(id, Upgrade)` and the same `INSERT` fails with `55P03`; **the version under the lock** (the first user's report, measured by them on PostgreSQL 17 and 18, not probed here): an `xmin`-versioned entity locked with `Upgrade` and with `UpgradeNoKey`, then changed and flushed in the same transaction, is written (the lock changes the row's `xmax`, not its `xmin`, so the versioned `UPDATE` still matches); requirement 5 under row-level security (the `RowSecurity` fixture: `FORCE ROW LEVEL SECURITY`, `NOBYPASSRLS` role, supplied session): a foreign row's locked `Get` returns `null`, a tracked row made invisible by changing `app.tenant_id` throws `StaleObjectStateException`.
4. **Docs.** XML docs (`LockMode`, the overloads: the transaction requirement, no refresh, the driver exceptions); a spec paragraph; ADR-0006/0011 headers point here.

## Deviations from NHibernate

| # | NHibernate | Torpor | Why |
|---|---|---|---|
| D1 | `LockMode` has `None`, `Read`, `Upgrade`, `UpgradeNoWait`, `Write`, `Force` (a class) | An enum with `None`, `Upgrade`, `UpgradeNoWait` and one addition (D7) | `Read` sends nothing on PostgreSQL (L1–L3), `Write` is refused as an argument (L2), `Force` cannot apply to `xmin` |
| D2 | A lock in autocommit is sent and released at once (L7) | Refused in an owned session without a user's transaction | A silent no-op is a correctness trap |
| D3 | Criteria lock renders `for update of this_` (L6) | `FOR UPDATE` | One table per statement |
| D4 | `Lock` reassociates a detached instance (**documented**) | Refused for an untracked instance | Torpor has no reattachment |
| D5 | Lock wait failure: `GenericADOException` wrapping `55P03` (L8) | The driver's `PostgresException` (`55P03`) unwrapped | Torpor surfaces driver exceptions as they are |
| D6 | Locked query rows already loaded: not observed | Version compared, `StaleObjectStateException` | Consistency with Decision 3 |
| D7 | No lock mode for `FOR NO KEY UPDATE` (L1) | `LockMode.UpgradeNoKey` | Locking a root must not make other transactions' inserts of its children wait; the first user needs it |

## Consequences

- Requirement 5 holds: a tracked entity is locked and verified in the database, a miss returns `null`.
- **Breaking:** `ISqlDialect` gains a required overload; `ISession` and `ICriteria<T>` gain members (implementers outside Torpor break).
- An unversioned entity can be locked while its in-memory state is older than the row it locked (L4 parity); locking is reliable for state only for versioned entities, which the documentation says.

## Open questions (for the owner)

1. **PostgreSQL row-lock strengths and `SKIP LOCKED`.** `FOR UPDATE` blocks other transactions' inserts of children whose foreign key references the locked row (they take `FOR KEY SHARE`), which `FOR NO KEY UPDATE` would not (**documented**, PostgreSQL manual, explicit row-level locks; not probed). **Recommendation:** keep `Upgrade` = `FOR UPDATE` (NHibernate's text, L1); add `LockMode` values for `FOR NO KEY UPDATE` and `SKIP LOCKED` only when a model needs them, as new values of `RowLockStrength`/`RowLockWait`. **Answered in part (owner, 2026-12-08, Amendment 1):** `FOR NO KEY UPDATE` is added as `LockMode.UpgradeNoKey`. **Still open, default not added:** `FOR SHARE`, `FOR KEY SHARE`, `SKIP LOCKED`, and a no-wait variant of `UpgradeNoKey`.
2. **A tracked entity whose row is gone or invisible under a locked `Get`:** `StaleObjectStateException` (Decision 3) or `null` with the entity left tracked. **Recommendation:** the exception. **Default:** the exception.
3. **A `LockAcquisitionException`** wrapping `55P03` (NHibernate has the name, its PostgreSQL dialect does not throw it, L8). **Recommendation:** not now; revisit with a provider-level error classifier. **Default:** the driver's exception.
4. **Unversioned tracked entities: compare or refresh under the lock** (select every column and compare with the snapshot, or refresh). **Recommendation:** no; map a version (`xmin` costs nothing) when the state matters. **Default:** lock only (L4 parity).
5. **`Refresh(entity, LockMode)`** (NHibernate has `Refresh`). **Recommendation:** out of scope; a new session reloads. **Default:** not built.

## Amendments

### Amendment 1 (2026-12-08): `LockMode.UpgradeNoKey`

- **What changed:** `LockMode` gains `UpgradeNoKey` (`FOR NO KEY UPDATE`) and `RowLockStrength` gains `NoKeyUpdate`, from the first implementation (Decisions 1, 3, 5, 6 and 9, deviation D7, Open question 1).
- **Why:** Open question 1 kept the mode out "until a model needs it". The first user's second module (written without Torpor, 2026-12-08) locks a person's row, reads its links, decides and writes, while other transactions insert links that reference the same person: `FOR UPDATE` makes those inserts wait on the foreign-key check, `FOR NO KEY UPDATE` does not. The owner (2026-12-08): "Sim, inclua o `LockMode.UpgradeNoKey` no ADR-0020."
- **Not changed:** `Upgrade` is still `FOR UPDATE` (NHibernate's text); no no-wait variant of the new mode; `FOR SHARE`, `FOR KEY SHARE` and `SKIP LOCKED` stay out.
