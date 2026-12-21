# ADR-0025: Session state and a pure dirty check

- **Status:** Accepted
- **Date:** 2026-12-09
- **Amends:** [ADR-0018](0018-supplied-connection.md), open question 2.
- **Amended by [ADR-0027](0027-jsonb-columns.md), Decision 6 (2026-12-11, #97 2026-12-21):** a JSON
  document member snapshots serialized UTF-8 bytes in `JsonbSnapshot`; its dirty check still
  serializes, using a pooled per-thread writer that allocates `0 B` for documents up to 64 KiB.

## Context

The application's unit of work commits its own transaction. It must refuse that commit loudly
when the session has unsaved writes or must be discarded, without performing a flush itself.

## Decision

1. Add `bool ISession.IsDirty()` (NHibernate's name) and `SessionState ISession.State { get; }`.
   `Torpor.Sessions.SessionState` has `Open = 0`, `Faulted = 1`, `Closed = 2`. These are required
   interface members: a breaking change for implementers; decorators forward both.
2. `IsDirty()` answers whether a flush would send at least one INSERT, UPDATE or DELETE. It
   includes new/deleted entities, generated snapshot differences, and collection cascades:
   untracked children admitted by Persist, and removed snapshot members deleted as orphans.
   A change reverted to its snapshot is clean. A membership change of a loaded, versioned owner
   produces a version-only UPDATE ([ADR-0024](0024-owner-version-on-collection-change.md),
   implemented), so it makes `IsDirty()` true even when no child row is written (a member removed
   and added back, an inverse edit with no child row write), unless the collection says
   `OptimisticLock(false)`. An unversioned owner's collection edit that writes no row is still not
   dirty merely because its modified flag is set.
3. No I/O or observable mutation. Reuse pending-write lookahead (never `Next()`, which marks
   entries) through `IFlushTarget.HasPendingWrites()` and generated collection visits through a
   **separate inspection visitor**, not a mode of the mutating pass. The visitor reads
   in-memory/queued members and orphan snapshots, looks up existing child trackers without
   creating them, and skips admission, linking, ownership-scan bookkeeping, collection adoption,
   initialization, touched flags and snapshot acceptance. A newly reachable child already proves
   an insert, so no recursive admission is necessary to answer the boolean. No flush or connection
   open occurs. Collection modification alone is not substituted for the actual cascade rules.
4. `State` exposes the existing lifecycle, not connection state: `Open` is usable; `Faulted`
   is the existing must-be-discarded condition after a session transaction rolls back, a commit
   or rollback has an unknown outcome, or a flush/driver call fails inside a supplied transaction.
   `Open` does not mean committable: a failed flush inside the session's own transaction marks it
   rollback-only without faulting the session. Existing retryable/rollback-only rules are unchanged.
   Usage errors and a lost connection alone do not fault the session: identity-map hits and Add
   remain usable. Disposal reports `Closed`,
   including disposal after a fault. Reading `State` never throws; existing policy getters keep
   their exemptions. `IsDirty()` throws `InvalidOperationException` with "must be discarded" when
   faulted, and `ObjectDisposedException` when closed.
5. Before the application's commit, check `State == SessionState.Open`, then `!IsDirty()`;
   otherwise throw without writing. These guards do not override a transaction's rollback-only
   status; its commit must still refuse after a failed flush even when the session is Open and clean.
   This is not a concurrency barrier: sessions remain confined to one logical flow, and the
   application still owns transaction lifetime and the final flush.
6. **Usage errors:** a collection state that the flush would refuse counts as dirty: inspection
   conservatively answers `true`, never throws and never calls such a state clean. In particular,
   a loaded owner's orphan-deleting collection replaced by a plain list, and a field holding
   another owner's persistent bag, are dirty even without a child write. A shared bag is a refusal,
   not a source of orphans of the receiving owner. Validation and its diagnostic remain the
   flush's job. The same pure field classification and membership predicates are consumed by
   execution (which throws) and inspection (which answers true). This includes an already-tracked
   member missing its back-reference, a key-owned member linked to another owner or loaded without
   a known owner, and refused tenant membership even in an unmodified initialized bag or before a
   child tracker exists. An isolated tracked entity whose tenant was altered also counts as dirty,
   using the flush's pure ownership predicate without advancing its verification cursor. Removed
   owners are skipped before identifier or ownership validation. Inspection stops after its first
   positive answer, without walking remaining owners or trackers.
   Tenant converter failures other than `TenantMismatchException` propagate from `IsDirty()`:
   they are configuration errors, not refused membership. The flush uses the same ownership
   predicate and would throw the same converter error; inspection does not swallow it.
7. Persist validates already-tracked members before admitting any new member of that collection.
   A Removed member after a new one therefore throws before any admission; new members are linked
   after tracked members. The candidate cursor rechecks standing, so a duplicated new instance is
   admitted, tenant-filled and linked only once. This more atomic ordering intentionally differs
   from the former single inline admission loop.

## NHibernate parity and deviation

The reference test [`DirtyCheckingCascadesWithoutFlushing`](../../tests/Torpor.Reference.NHibernate/Sessions/DirtyCheckingCascadesWithoutFlushing.cs)
against the PostgreSQL Testcontainers fixture with NHibernate 5.7.1 observes an initialized inverse
all-cascade bag: `Contains(newChild)` was false before `IsDirty()`, `IsDirty()` returned true, and
`Contains(newChild)` was true afterwards. No child row existed on either another connection or
the session's own transaction (native count query under Manual flush mode): **it cascaded but did
not flush**. Torpor intentionally does not admit that child during inspection, to meet the unit of
work's no-side-effect contract. `State` is Torpor's addition and enforces the existing fault rules,
not NHibernate's more permissive exception handling (ADR-0018).

## Consequences

Checks run cheapest-first: pending writes, collection inspection, then tenant ownership. A clean,
large tenant-scoped session pays one full O(n) tenant ownership scan per `IsDirty()` call; inspection
does not advance the write pass's verification cursor. Unmodified bags skip per-member standing,
back-reference and owner-link probes, but still verify tenant membership.

Pure inspection costs a snapshot scan and, when necessary, a collection scan; no performance
claim or allocation guarantee is made. Unknown database contents of lazy collections are never
loaded: an owner deletion is already a pending DELETE, and queued additions are available in
memory. Mapping/usage validation remains the flush's job; inspection does not run a mutating
preflight. Execution and inspection consume the same pure queries for new Persist members and
tracked snapshot orphans, field classification and membership refusals, so their definitions cannot
drift between the two paths. Only the write visitor advances the tracker's ownership scan.

Follow-up: use this pure inspection for `RejectPendingThenExecute`'s collection-only changes
instead of a mutating cascade preflight. Its Auto-flush behavior is deliberately unchanged here.

ADR-0024 is implemented: `OwnerVersionChange.IsDue`, next to `NewMemberCandidates` and
`OrphanCandidates` in `src/Torpor/Sessions/Collections/`, is the one pure query. The write pass
sets the owner's version-due mark with it and `CollectionWriteInspection` answers `IsDirty()` with it,
so a membership change that would set the mark is dirty before any cascade has run. The mark lives
only between the pass and the writes of one flush (a failed flush leaves nothing flagged and the next
pass recomputes it), so `IFlushTarget.HasPendingWrites()` does not see it: a collection-only change stays
the known limit of `RejectPendingThenExecute`.
