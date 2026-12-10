# ADR-0007: Session delete and flush write ordering

- **Status:** Accepted (2026-12-07), Phase 1 of `plans/developer-journey-8020.md`.
- **Date:** 2026-12-07
- **Amends** [ADR-0004](0004-dialect-binding-and-runtime-contract.md): the flush writes inserts,
  then updates, then deletes (it used to write each entity type's writes in creation order).
- **Amends** [ADR-0006](0006-query-runtime-contract.md), Decision 1: `ISqlDialect` gains
  `Write(DeleteStatement, SqlTextWriter)`. A third-party dialect fails to compile until it adds it.
  `ISession` gains `Delete`, so a third-party implementer of `ISession` breaks the same way.
- **Amended by** [ADR-0024](0024-owner-version-on-collection-change.md), Decision 3 (2026-12-09): the flush gains a leading guard phase, the version-only updates of the owners whose collection changed, verified before the inserts, updates and deletes, which are unchanged.
- **Amended by** [ADR-0010](0010-optimistic-concurrency.md), Decision 3 (versioned deletes): a
  `DELETE` of a versioned entity checks the version and throws `StaleObjectStateException` when it
  affects no row; an unversioned entity keeps the silent 0-row delete described here.
- **Evidence:** the code at `f0588e9`; NHibernate's `ISession.Delete` and its flush order
  (inserts, updates, deletes), from the owner's NHibernate-first principle (ADR-0006).

## Context

A session can add and update entities but not delete them. Deleting is the first thing a real
project needs after create and update. NHibernate's `ISession.Delete(entity)` is the model: it marks
the entity, performs no I/O, and the next flush sends the `DELETE`.

## Decision 1: `ISession.Delete<TEntity>(TEntity entity)` marks, and the flush deletes

- `Delete` performs no I/O, like `Add`. There is no `DeleteAsync`: it would have nothing to await,
  and `Add` has none either. The flush that sends the statement already has both forms.
- The tracker gets a **removed** state. A removed entry is still in the identity map, so a second
  instance with its identifier is still refused; it is not written by an update.
- A successful flush removes the entry from the identity map (the row is gone), so a later `Get`
  asks the database again.
- A failed flush returns the entry to removed, like every other write (ADR-0004, failure rules).

## Decision 2: what each situation does

| Situation | Behaviour | Reason |
|---|---|---|
| `Get` of a removed entity | Returns `null`, without a query. `GetAsync` likewise. | NHibernate returns null for an entity deleted in the session; a query would load the row again and break the identity map. |
| `Add` of the removed instance | Cancels the delete: the entry is loaded again, and its changes are still written. If the session never saw the instance (the entry came from `Delete` of an untracked instance), the entry is new again, so the flush inserts it. | NHibernate re-saves a deleted instance and unschedules the delete. An instance the session never read is not known to exist: an `INSERT` of a row that still exists fails loudly with a key violation, where assuming it loaded would lose the write silently. |
| `Delete` of an entity added and not yet flushed | Cancels the insert: the entry leaves the identity map and no SQL is sent. | There is no row to delete; the plan fixes it. |
| `Delete` of an entry that is new only because a `Delete` of an unseen instance was cancelled by `Add` (`Delete`, `Add`, `Delete`) | Goes back to removed: the flush sends the `DELETE`. | The session never saw the instance, so its row may exist; forgetting the entry would lose the delete. |
| `Delete` twice | The second call does nothing. | Idempotent while the entity is removed. |
| `Delete` of an instance that is not tracked | Tracked as removed, so the flush sends `DELETE ... WHERE key = ?`. It is assumed to exist; a later `Add` of that instance cancels the delete and tracks it as new (see `Add` above). | NHibernate deletes a detached instance. Deviation: it first selects the row to tell a transient from a detached instance; Torpor assigns identifiers, so it does not spend that query. |
| `Delete` of an instance whose identifier another instance holds | Throws `InvalidOperationException`, as `Add` does. | The identity map holds one instance per identifier. |
| `Delete` of an instance the session already tracks under another identifier (`Get(A)`, the id altered to B, `Delete`) | Throws the altered-identifier `InvalidOperationException` at once, and marks nothing. | Without it the miss on B would track the instance twice, and the flush would delete B's row, which is someone else's, and leave A. |
| `Delete` of an entity type without a mapping | Throws `InvalidOperationException`, as `Add` does. | Same lookup. |
| `Delete` while a query of this entity type reads its rows (the key is reserved by the staging set) | Throws `InvalidOperationException`, as `Add` does. | ADR-0006, Decision 9. |
| `Delete` or `Add` of an entity the running flush is writing (a converter that calls back into the session) | `Delete` of an entry being inserted, updated or deleted throws `InvalidOperationException`; so does `Add` of one being deleted. | The entry is between states; the flush decides its outcome. |
| `Get` whose row carries another key than the requested one (a non-binary collation) and that key is removed | Returns `null`. | `Get` never returns a removed entity, by whichever key it finds it. |
| A query returns a row whose entity is removed (`FlushMode.Manual`) | Returns the tracked instance, as it does for any tracked entity. | A result list cannot hold a `null`. In the other modes a query flushes first, so the row is already gone. Deviation from `Get`, listed below. |

## Decision 3: a delete that affects 0 rows is silent, for now

The flush does not read the affected-row count of any write: an atomic batch reports one total,
and an `UPDATE` of a vanished row is silent today. A `DELETE` follows them, so the target state
"the row is gone" holds either way.

Phase 4 (optimistic concurrency) adds the check where it matters: a versioned entity's `UPDATE` and
`DELETE` carry the version and throw `StaleObjectStateException` on 0 rows. It will also need the
per-statement counts of a batch, so it is designed there, not guessed here.

## Decision 4: flush order is inserts, updates, then deletes

> Header note ([ADR-0024](0024-owner-version-on-collection-change.md), implemented): a leading guard phase now precedes this order, one version-only update per loaded, versioned owner whose collection changed, sent alone and verified before anything below. The order below is unchanged.

- The flush walks every entity type for inserts, then every type for updates, then every type for
  deletes. Within one type, entries are written in the order they were tracked. `DbBatch`
  batching, the implicit transaction, the failure rollback and the open-reader guard are unchanged.
- **Ordering hook for Phase 2.** Each tracker has a `FlushRank`, a value given to its constructor
  (0 for every type today). Types with a lower rank are inserted and updated first and deleted
  last, so a parent type ranks below the types that reference it. With equal ranks, inserts and updates
  follow tracker creation order and **deletes follow it in reverse**. Neither is a foreign-key
  guarantee: every rank is 0 today, so the order across types depends on which type the session
  touched first.
  One type, `FlushOrder`, owns the trackers' placement, the walk direction of each write kind and
  the kind sequence; the cursor only navigates through it.
- **A tracker created during a flush.** A converter that calls `Add` or `Delete` while a write
  binds, for an entity type the session has not touched, creates a tracker and places it while the
  cursor walks the list. The invariant: no write is lost or repeated, because a write is marked
  before it is sent and an unsent one stays pending. The new tracker's writes are sent by this
  flush or by the next one, whichever the walk reaches (a test asserts exactly one `INSERT` and one
  `DELETE` across two flushes). The walk does not snapshot the trackers: that would cost an
  allocation per flush for a case no converter should create.
- **The limit of a rank.** A rank orders types, so it orders only foreign keys between different
  types that form no cycle. A self-referencing many-to-one (such as `Category.Parent`) and a cycle
  between types cannot be ordered by type: they need per-entity ordering, or a post-insert foreign
  key `UPDATE`. Phase 2 decides which, and what else it changes with it; this phase does not claim
  to settle it.
- **The order holds within one type too.** Deleting a row and inserting another with a different
  identifier that reuses a `UNIQUE` non-key value fails on the `INSERT`, because the insert is
  written before the delete (the same as NHibernate). The workaround is a flush between the
  `Delete` and the `Add`.
- The statement is `DELETE FROM table WHERE key = ?`, built as a public `DeleteStatement` node
  (`DeleteStatement.From(table, where)`; the condition is required, as for `UpdateStatement`) and
  rendered by the dialect. The key is bound by the generated `BindId`, the same as `SelectById`.

## Assumptions and known costs

- The tracker remembers the identifier each entry was tracked with. The `DELETE` is bound with it,
  and the identity-map removal uses it, never the entity's current key. Like NHibernate, which
  throws `HibernateException` ("identifier of an instance of X was altered from A to B"), the flush
  throws `InvalidOperationException` for an entry about to be updated or deleted whose identifier
  no longer equals the tracked one. It checks only the entries it is about to write, as it finds
  them (so an unchanged entity pays nothing); the writes stay pending, by the usual failure rules.
  An entity that is not written is not checked, and an insert is not checked either (it is not
  tracked under another key yet).
- **Where the altered identifier is caught.** `Delete` of an instance the identity map does not
  know by its current identifier scans the tracker's entries by reference, and throws the same
  error if the instance is tracked under another identifier. The scan is on that miss path only
  (an untracked delete, rare); `Get`, hydration and `Add` pay nothing. `Add` does not scan: an
  instance added after its identifier was altered misses the map and is tracked twice, and the
  insert of the second entry then fails visibly (a key violation or a stale row), not by losing
  data. The scan is linear in the tracker's entries (tombstones included), so deleting N untracked
  instances in one session costs O(N^2); measure it with `--compare` before relying on it.
- **An identifier changed with no other change is not detected.** The generated `Changes` never
  compares the identifier (it is the key, not an updatable column), so the flush sees nothing to
  write and sends nothing; a test asserts it. NHibernate throws. Checking would put a
  per-entity comparison on the unchanged-flush path, which Torpor does not pay (see Deviations).
- **Unseen entries.** An entry that came from the delete of an instance the session never saw is
  marked *unseen*: a flag of the entry table, set and read by the tracker, not an `EntryState`,
  because a failed flush returns the entry to its previous state and would lose a state value but
  keeps the flag. The mark clears when the entry is written as loaded or forgotten. While it is
  set, `Add` makes the entry new and `Delete` of it returns it to removed.
- `FlushRank` is a read-only value of the tracker, not yet fed by the mapping: the catalog creates
  every tracker with rank 0. Phase 2 passes the rank it computes from the foreign keys; the
  ordering rule in `FlushOrder` is tested with ranked trackers.
- A deleted entry keeps its index (a tombstone, `Gone`), so a session that deletes many entities
  scans them in each of the three passes. The cost also applies to `Add` then `Delete` before a
  flush: the entry is forgotten without a `DELETE`, and its index stays. Measure it with `--compare` before Phase 2 adds passes.
- `Delete(x)` then `Add(x)` for an instance the session never saw ends as new, so the flush
  inserts it. That is the price of Decision 2's untracked delete; an instance that was loaded
  before `Delete` ends as loaded.
- `Get` and a query differ for a removed entity under `FlushMode.Manual` (Decision 2): `Get`
  answers `null`, a query returns the tracked instance. In the other modes a query flushes first.

## Deviations from NHibernate

| Behaviour | NHibernate | Torpor | Reason |
|---|---|---|---|
| A delete of 0 rows | `StaleStateException` | Silent (Phase 4: versioned entities throw) | Decision 3. |
| `Delete` of an untracked instance | Selects the row first to decide transient or detached | Deletes by identifier directly | Assigned identifiers; one query less. |
| An identifier changed with no other change | Throws `HibernateException` | Nothing is sent, nothing is thrown | The generated `Changes` does not compare the key; a check would cost every unchanged flush. |
| A query meets a removed entity (`Manual` flush) | Resolved by its persistence context | Returns the instance | A list cannot hold `null`. |

## Consequences

- A third-party `ISqlDialect` needs `Write(DeleteStatement, ...)`, and a third-party `ISession`
  needs `Delete`: breaking changes, approved as pre-release (the plan's 80/20 mode). The commit
  is marked `!`.
- The get-by-id hit path adds one state byte compare to the identity-map lookup (the removed
  state), made by the tracker; the entry table is a neutral store.
- Phase 2 can order foreign-key writes between acyclic types by setting a rank; the cases a rank
  cannot order are listed in Decision 4. Phase 4 can add the row-count check without touching the
  ordering.
