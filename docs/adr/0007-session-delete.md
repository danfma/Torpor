# ADR-0007: Session delete and flush write ordering

- **Status:** Proposed (2026-12-07), Phase 1 of `plans/developer-journey-8020.md`.
- **Date:** 2026-12-07
- **Amends** [ADR-0004](0004-dialect-binding-and-runtime-contract.md): the flush writes inserts,
  then updates, then deletes (it used to write each entity type's writes in creation order).
- **Amends** [ADR-0006](0006-query-runtime-contract.md), Decision 1: `ISqlDialect` gains
  `Write(DeleteStatement, SqlTextWriter)`. A third-party dialect fails to compile until it adds it.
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
| `Add` of the removed instance | Cancels the delete: the entry is loaded again, and its changes are still written. | NHibernate re-saves a deleted instance and unschedules the delete. |
| `Delete` of an entity added and not yet flushed | Cancels the insert: the entry leaves the identity map and no SQL is sent. | There is no row to delete; the plan fixes it. |
| `Delete` twice | The second call does nothing. | Idempotent while the entity is removed. |
| `Delete` of an instance that is not tracked | Tracked as removed, so the flush sends `DELETE ... WHERE key = ?`. It is assumed to exist: a later `Add` of that instance cancels the delete and tracks it as loaded. | NHibernate deletes a detached instance. Deviation: it first selects the row to tell a transient from a detached instance; Torpor assigns identifiers, so it does not spend that query. |
| `Delete` of an instance whose identifier another instance holds | Throws `InvalidOperationException`, as `Add` does. | The identity map holds one instance per identifier. |
| `Delete` of an entity type without a mapping | Throws `InvalidOperationException`, as `Add` does. | Same lookup. |
| `Delete` while a query of this entity type reads its rows (the key is reserved by the staging set) | Throws `InvalidOperationException`, as `Add` does. | ADR-0006, Decision 9. |
| `Delete` of an entity the running flush is writing (a converter that calls back into the session) | Throws `InvalidOperationException`. | The entry is between states; the flush decides its outcome. |
| A query returns a row whose entity is removed (`FlushMode.Manual`) | Returns the tracked instance, as it does for any tracked entity. | A result list cannot hold a `null`. In the other modes a query flushes first, so the row is already gone. Deviation from `Get`, listed below. |

## Decision 3: a delete that affects 0 rows is silent, for now

The flush does not read the affected-row count of any write: an atomic batch reports one total,
and an `UPDATE` of a vanished row is silent today. A `DELETE` follows them, so the target state
"the row is gone" holds either way.

Phase 4 (optimistic concurrency) adds the check where it matters: a versioned entity's `UPDATE` and
`DELETE` carry the version and throw `StaleObjectStateException` on 0 rows. It will also need the
per-statement counts of a batch, so it is designed there, not guessed here.

## Decision 4: flush order is inserts, updates, then deletes

- The flush walks every entity type for inserts, then every type for updates, then every type for
  deletes. Within one type, entries are written in the order they were tracked. `DbBatch`
  batching, the implicit transaction, the failure rollback and the open-reader guard are unchanged.
- **Ordering hook for Phase 2.** Each tracker has a `FlushRank` (0 for every type today). Types
  with a lower rank are inserted and updated first and deleted last, so a parent type ranks below
  the types that reference it. Equal ranks keep creation order. Phase 2 supplies the ranks from the
  foreign keys; nothing else changes.
- The statement is `DELETE FROM table WHERE key = ?`, built as a public `DeleteStatement` node
  (`DeleteStatement.From(table, where)`; the condition is required, as for `UpdateStatement`) and
  rendered by the dialect. The key is bound by the generated `BindId`, the same as `SelectById`.

## Assumptions and known costs

- An identifier does not change while its entity is tracked (an assigned key is immutable). The
  flush derives the key of a `DELETE` and of the identity-map removal from the entity itself.
- `FlushRank` is a virtual member of the tracker, not yet fed by the mapping. Phase 2 sets it from
  the catalog (by passing it to the tracker's constructor); the hook is the ordering rule in
  `FlushSequence`, which is tested with ranked trackers.
- A deleted entry keeps its index (a tombstone, `Gone`), so a session that deletes many entities
  scans them in each of the three passes. Measure it with `--compare` before Phase 2 adds passes.
- `Delete(x)` then `Add(x)` for an instance the session never saw ends as loaded, not new, so no
  `INSERT` follows. This is the price of Decision 2's untracked delete; `Add` of a new instance
  that was never passed to `Delete` still inserts.

## Deviations from NHibernate

| Behaviour | NHibernate | Torpor | Reason |
|---|---|---|---|
| A delete of 0 rows | `StaleStateException` | Silent (Phase 4: versioned entities throw) | Decision 3. |
| `Delete` of an untracked instance | Selects the row first to decide transient or detached | Deletes by identifier directly | Assigned identifiers; one query less. |
| A query meets a removed entity (`Manual` flush) | Resolved by its persistence context | Returns the instance | A list cannot hold `null`. |

## Consequences

- A third-party `ISqlDialect` needs `Write(DeleteStatement, ...)`: a breaking change, approved as
  pre-release (the plan's 80/20 mode). The commit is marked `!`.
- The get-by-id hit path adds one state check to the identity-map lookup (the removed state).
- Phase 2 can order foreign-key writes by setting a rank; Phase 4 can add the row-count check
  without touching the ordering.
