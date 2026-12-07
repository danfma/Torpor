# Benchmark 0006: what optimistic concurrency costs, not measured yet

Phase 4 of `plans/developer-journey-8020.md` (ADR-0010). This is a note, not a report: no number
below was measured. It records what a later run must measure, so a reader does not take the
absence of a regression for evidence.

Written on 2026-12-07. **Development notes, not a public claim.**

**Read this first.**

- **Unmeasured: the lookahead of a multi-write flush.** A flush of several writes in a session
  that has a versioned tracker looks ahead for an update or a delete of a versioned type
  (`PendingWriteCursor.HasCheckedWrite`, ADR-0010 Decision 3). The lookahead recomputes the dirty
  checks of the loaded versioned entities, which the flush then computes again to write them. It
  runs only with several writes, no transaction around the flush and a versioned tracker; a
  session with no versioned entity skips it with one check. Neither case has been timed.
- **Unmeasured: the transaction round trip.** A multi-write flush with a versioned update or
  delete no longer runs as one atomic batch: it runs in the implicit transaction (begin, batch,
  commit), so it pays the round trips of the transaction that the atomic batch avoided. An
  insert-only flush and a flush of unversioned entities keep the atomic batch. The size of the
  difference per provider is a reading of the code, not a measurement.
- **The gate is pending.** Run `scripts/run-benchmarks-cloud.sh --compare main --rounds 3 -- ...
  --launchCount 3` on the load-modify-flush scenario with an `Order` (versioned) and with an
  unversioned entity: the unversioned one must not regress; the versioned one is recorded here,
  not blocking. Until that run exists, this phase's performance claim is "no measured
  regression", which is not the same as "none".
