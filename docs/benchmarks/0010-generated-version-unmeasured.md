# Benchmark 0010: what a database-generated version costs, not measured yet

ADR-0016 (a database-generated version, PostgreSQL's `xmin`). This is a note, not a report: no
number below was measured. It records what a later run must measure, and why the code shows no
change for the paths that do not use it.

Written on 2026-12-08. **Development notes, not a public claim.**

**Read this first.**

- **Unmeasured: the `load-modify-flush` benchmark with `--compare main`.** It was not run for this
  change (`plans/developer-journey-8020.md` conventions). The gate is pending: run
  `scripts/run-benchmarks-cloud.sh --compare main --rounds 3 -- ... --launchCount 3` on the
  load-modify-flush scenario with an `Order` (counter version) and with an unversioned entity. Both
  must not regress; a generated-version entity (a `Customer` with `xmin`) is recorded here, not
  blocking. Until that run exists, the claim is "no measured regression", which is not "none".
- **What the code shows for a session that has no generated-version entity.** It runs the same
  executions as before, through the same execute calls, as the fake tests prove
  (`SessionGeneratedVersionTests.ACounterVersionedAndAnUnversionedFlushNeverReadAReturnedVersion`
  counts writes run with `ExecuteReader`: 0). The extra work is:
  - one property read per flush, `EntityTrackers.HasGeneratedVersions`, to fill
    `FlushProfile.ReadsVersions`;
  - one `bool` branch per execution (`_readsVersions`);
  - `BatchWriteChecks.Note` makes one more virtual call per write of a batch, `ReturnsVersion`, only
    when `readsVersions` is true, which it is not on this path;
  - `AtomicBatch` and `BatchInTransaction` call `CaptureAffected` and `Verify` on the checks, which
    do nothing when no write was recorded. Their async methods are single state machines, as before.
  - A batch with a counter write still allocates the one list it allocated before (the entries are
    larger, a struct of a position, a write and three flags).
  None of this was timed.
- **What a generated-version entity costs, by reasoning.** Zero extra round trips in every execution
  (ADR-0016, Decision 4): the version comes back on the write's own `RETURNING`. A write that returns
  a version runs with `ExecuteReader` instead of `ExecuteNonQuery`, which allocates a reader per
  returning command (a batch: one). The size of that difference is not measured.
- **The choice is per session, not per flush.** `FlushProfile.ReadsVersions` is true as soon as the
  session tracks any entity type with a generated version, even one only loaded by `Get`. From then
  on every flush of that session runs the reading executions, including flushes that write only
  counter-versioned or unversioned entities; those writes still use `ExecuteNonQuery` inside them.
  Since the Ordering sample's `Customer` maps `xmin`, most of its sessions take this path. The
  pending `--compare main` run must include this case: a session that loaded a `Customer` and
  flushes only an `Order`.
