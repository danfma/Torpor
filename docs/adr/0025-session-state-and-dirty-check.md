# ADR-0025: Session state and a pure dirty check

- **Status:** Accepted
- **Date:** 2026-12-09
- **Amends:** [ADR-0018](0018-supplied-connection.md), open question 2.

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
   A change reverted to its snapshot is clean. An inverse collection edit that produces no row
   write is not dirty merely because its modified flag is set.
3. No I/O or observable mutation. Reuse pending-write lookahead (never `Next()`, which marks
   entries) and generated collection visits in a **read-only cascade mode**. The mode reads
   in-memory/queued members and orphan snapshots, looks up existing child trackers without
   creating them, and skips admission, linking, ownership-scan bookkeeping, collection adoption,
   initialization, touched flags and snapshot acceptance. A newly reachable child already proves
   an insert, so no recursive admission is necessary to answer the boolean. No flush or connection
   open occurs. Collection modification alone is not substituted for the actual cascade rules.
4. `State` exposes the existing lifecycle, not connection state: `Open` is usable; `Faulted`
   is the existing must-be-discarded condition after a session transaction rolls back, a commit
   or rollback has an unknown outcome, or a flush/driver call fails inside a supplied transaction.
   Existing retryable/rollback-only rules are unchanged. Usage errors and a lost connection alone
   do not fault the session: identity-map hits and Add remain usable. Disposal reports `Closed`,
   including disposal after a fault. Reading `State` never throws; existing policy getters keep
   their exemptions. `IsDirty()` throws `InvalidOperationException` with "must be discarded" when
   faulted, and `ObjectDisposedException` when closed.
5. Before the application's commit, check `State == SessionState.Open`, then `!IsDirty()`;
   otherwise throw without writing. This is not a concurrency barrier: sessions remain confined
   to one logical flow, and the application still owns transaction lifetime and the final flush.

## NHibernate parity and deviation

A throwaway TUnit probe in `tests/Torpor.Reference.NHibernate` (not committed), run on 2026-12-09
against its PostgreSQL Testcontainers fixture with NHibernate 5.7.1, observed an initialized inverse
all-cascade bag: `Contains(newChild)` was false before `IsDirty()`, `IsDirty()` returned true, and
`Contains(newChild)` was true afterwards. No child row existed on either another connection or
the session's own transaction (native count query under Manual flush mode): **it cascaded but did
not flush**. Torpor intentionally does not admit that child during inspection, to meet the unit of
work's no-side-effect contract. `State` is Torpor's addition and enforces the existing fault rules,
not NHibernate's more permissive exception handling (ADR-0018).

## Consequences

Pure inspection costs a snapshot scan and, when necessary, a collection scan; no performance
claim or allocation guarantee is made. Unknown database contents of lazy collections are never
loaded: an owner deletion is already a pending DELETE, and queued additions are available in
memory. Mapping/usage validation remains the flush's job; inspection does not run a preflight.
