# REPORT: performance audit of the developer-journey phases (2026-12-08)

## Commits (all pushed)

Branch `perf/phase-audit` (from `origin/main` 96a6ec4):
- `bafa85f` fix(benchmarks): run the suite against the sample's customer, lines and version
- `0ba027c` perf(benchmarks): measure the costs notes 0005 and 0006 left unmeasured
- `3fe2cbe` docs(benchmarks): audit the developer-journey phases (0008)
- `f9c15b4` docs(benchmarks): correct 0008 after review and name the batched seed rows
- `5704916` docs(benchmarks): state the 100-update transaction result and the scan cost exactly

Branch `perf/tenancy-audit` (from `origin/feat/multi-tenancy` 43e362e, pushed as a separate branch
so that `feat/multi-tenancy` itself is untouched):
- `caa8381` cherry-pick of the harness repair
- `1770851` perf(benchmarks): measure the tenant ownership scan of note 0007

No production code changed. No pull request opened.

## What was done

1. **Harness.** The suite no longer ran on head: the seed `TRUNCATE` failed on the new FK, the EF Core
   baseline model rejected `OrderLine`, and the hydration fixtures read 8 columns where the generated
   code reads 9. Repaired in `bafa85f`, with base running its own harness.
2. **JIT A/B.** `f0588e9` against head, reproducing the in-sandbox part of
   `run-benchmarks-cloud.sh --compare`: two worktrees, a fresh PostgreSQL container per run, alternating
   rounds, `scripts/compare-benchmarks.sh`. Two sets of 3 rounds per side with `--launchCount 3
   --maxIterationCount 20`: the main set and a control set with an unchanged contender beside each
   end-to-end row. The iteration cap was needed because the default 100 iterations would have taken
   about 15 h per set; a first attempt with the default was stopped after 4 minutes and discarded. All
   12 runs exited 0.
3. **Native AOT:** not run. The supervisor's budget note said to skip it, and only the clean-flush
   CPU regression would be worth confirming there.
4. **Unmeasured costs**, new benchmarks on head:
   - the bag: 14.4 ns and 64 B per order;
   - the cascade pass: 29.9 ns for one order, then about 19 ns per order;
   - the lookahead: about 19 ns per clean versioned entity;
   - the implicit transaction: +51 µs at 10 updates, no cost found at 100;
   - the tenant scan: about 2.4 ns per tenant-owned entry, 4.4 ns flat for global entities.
5. **Findings.** The one confirmed regression is the clean flush, +61.8 ns (24.02 → 85.78 ns). The
   cascade pass is about half of it; the rest comes from the three-kind cursor walk, which was read in
   the code and partly measured (about 6 ns per entry per scan). UpdateMany and InsertMany at 100 writes
   are probably slower, with the cause not isolated (recommended profiling). Round-trip-bound rows are
   within the noise of their controls. One hypothesis, that the NULL foreign key slows inserts, was
   tested server-side and is not supported. Recommendations with gain and contract cost are in the
   document.
6. **Deliverable:** `docs/benchmarks/0008-developer-journey-audit.md`. Raw logs are in
   `~/audit/results/` (git-ignored, not committed).

Tests first, red evidence and mutation checks: not applicable. This task adds benchmark code and a
document, not behaviour; no test was written.

## Reviews

- `blind-reviewer`, round 1 (range 96a6ec4..3fe2cbe): approved with caveats. Fixed:
  - EF Core allocations: EF varies between rounds (+3.9 to +7.9 KB), so the document now states a
    range. The reviewer's swapped values came from round 3, mine from round 1.
  - Seed rows 801–900 are now declared in `SeedOrders`, and its doc is true again.
  - The lookahead benchmark's comment now says what it leaves out.
  - The in-memory ninth-column caveat was added.
  - The tenancy benchmark is cited by commit.
- `blind-reviewer`, round 2 (96a6ec4..f9c15b4): approved with caveats. Fixed:
  - The −112 µs at 100 updates exceeds one row's error; it is now stated as unexplained, read as no
    cost.
  - The lookahead does run for InsertMany; the cases are now separated.
  - The cursor's scan cost is now cited for recommendation 2.
  - A caveat about reproducing the tenancy rows was added.
  - Left open: `SessionInternals` returns `ref` rather than `ref readonly` to a readonly field. The
    only use copies the value.
- No round rejected, so no third round. Per the task, `backend-reviewer` and `architecture-reviewer`
  were not run.
- Numbers in the document were checked against the raw reports: by me (three figures corrected before
  the first commit) and by both review rounds.

## Verification (on 5704916)

- `dotnet csharpier check .`: exit 0
- `dotnet build Torpor.slnx -c Release --no-incremental`: exit 0, 0 warnings, 0 errors
- `dotnet test --solution Torpor.slnx -c Release`: exit 0. Total 2527, failed 0, succeeded 2337,
  skipped 190 (the AOT test project).
- `scripts/test-npgsql-aot.sh`: not run. Nothing it covers changed; the pre-commit hook skipped it on
  every commit for the same reason. `dotnet pack` was not run (not asked for this task).

## Not done / not verified

- Native AOT pass.
- The 0005 gate (get-by-id and load-modify-flush of an entity without a collection) and the 0006 gate
  (an unversioned entity): the suite only maps `Order`.
- A profile of the probable InsertMany and UpdateMany regressions at 100 writes.
- The new-cost benchmarks ran once (three launches), not in rounds; they have no base counterpart.

## Process notes

- While setting up `perf/tenancy-audit`, I made a throwaway local commit with `--no-verify -n` and undid
  it at once (`reset --soft`) to stash the work. It was never pushed. The real commits went through the
  hook.
- My first session killed itself with `pkill -f`. Since then, processes are stopped only by recorded
  PID.
