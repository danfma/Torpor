# Benchmark 0005: what one-to-many collections cost, not measured yet

Phase 3 of `plans/developer-journey-8020.md` (ADR-0009). This is a note, not a report: no number
below was measured. It records what the Decision 10 benchmark gate must still measure, so a reader
does not take the absence of a regression for evidence.

Written on 2026-12-07. **Development notes, not a public claim.**

**Read this first.**

- **Unmeasured: one `PersistentBag<T>` per hydrated `Order`.** The sample's `Order` now owns
  `Lines`, so hydrating an order allocates one uninitialized bag, and discards the list the domain's
  constructor created (ADR-0009, Decision 2). An entity with no collection allocates nothing more
  than before, but that is a reading of the generated code, not a measurement. The fixtures that
  read `Order` (`NpgsqlRowBenchmarks`, the get-by-id and load-modify-flush scenarios of benchmark
  0001) change baseline with this phase.
- **Unmeasured: the cascade scan.** A flush of a session that touched a type with collections reads
  one field per entity of that type to find modified collections (ADR-0009, Decision 5 and Open
  question 6). A session with no such type skips it with one check. Neither case has been timed.
- **Unmeasured: a delete that loads.** Deleting a loaded parent selects its children before the
  `DELETE`, one statement per unloaded collection and per cascaded level. N+1 across many parents is
  real; its cost has not been recorded.
- **The gate is pending.** Decision 10 asks for `scripts/run-benchmarks-cloud.sh --compare main
  --rounds 3 -- ... --launchCount 3`: get-by-id and load-modify-flush of an entity **with no
  collection** must not regress; the cost of the bag on `Order` is recorded here, not blocking. Until
  that run exists, this phase's performance claim is "no measured regression", which is not the same
  as "none".
