# Report: perf/flush-fast-path (2026-12-08)

All commits are pushed to `origin/perf/flush-fast-path` (no PR opened):

| Commit | What |
|---|---|
| f3f6967 | perf(benchmarks): seed of 1,400 orders; in-memory benchmarks load the 1,000 childless orders from row 401; 900 unlinked customers |
| b6eb123 | perf(benchmarks): new `CleanFlushMatrixBenchmarks` (orders / customers / lines × 1, 100, 1000) |
| 7bde747 | perf(sessions): recommendation 1, cascade fast path for a loaded owner's untouched bag |
| 441b111 | perf(sessions): recommendation 2, per-tracker New/Removed counts; insert/delete steps skip a tracker with none |
| 6680c81 | refactor: backend-reviewer fixes (doc comment order, static method placement) |
| 5358c50 | docs: `docs/benchmarks/0013-clean-flush.md`, one line in the plan's "Performance audit", one-line pointer in 0009 |

## Per item

1. **Baseline on today's main.** The seed change did make the cascade-pass and lookahead benchmarks measure different work: 200 of the 1000 orders had non-null customer keys. I fixed that first in its own commit (f3f6967). The suite has no tenant-scoped entity, so there is no tenant row; this is stated in the note. Baseline (base = b6eb123, no production change): one order 146.88 ns, 1000 orders 63.5 µs, cascade pass 42.5 µs at 1000. Full table in note 0013.
2. **Fixes, one per commit, each measured against the one before** (one run of 3 launches per commit, cores 0–3 pinned):
   - **Rec 1 (7bde747).** `main` tested `Modified: false` only after two generic interface calls (loader, child tracker). The fast path now sits at the top of `CollectionCascadePass.Visit`: loaded owner, its own bag, this session's loader (`ICollectionLoaders.Holds`), unmodified, unread. I chose the pass over the generated `CascadeCollections` (same test, no change to the generated contract). Results: CascadePass 42.5 → 6.1 µs at 1000; Orders[1] 146.9 → 80.0 ns.
     Tests: `TheUnreadCollectionOfALoadedParentSharedWithAnotherLoadedParentThrowsAtTheFlush`, `TheUnreadBagOfADisposedSessionPutBackOnALoadedParentIsReboundByTheFlush`, `TheUnreadCollectionOfALoadedParentReplacedByAPlainListThrowsAtTheFlush`. All pass with the fast path off (main's behaviour). Mutations, each built and run: removing the owner check fails the shared-bag test; removing the loader check fails the foreign-bag test; removing the mode check fails 6+ delete-cascade tests.
   - **Rec 2 (441b111).** Counts live in `EntityEntryTable`. All state changes go through Append, SetState, MarkLoaded and Forget, each of which does Leave(old) and Enter(new). Results: Customers[1000] 14.9 → 6.5 µs; Orders[1] 80.0 → 70.9 ns; Orders[1000] 30.8 → 22.1 µs.
     Red: the 5 count tests failed against stubbed counts, e.g. `CountsTheNewAndRemovedEntriesItIsGiven`: "Expected to be equal to (2, 1) but received (0, 0)".
     Mutations: Forget without Leave → 2 fail. MarkLoaded without Leave first survived, so I added `AnEntryMarkedLoadedIsNoLongerCountedAsNew`, which then failed. SetState without Leave → 3 fail. SetState without Enter → 3 table tests and 4 `EntityTrackerWriteStepsTests` fail (rejected or cancelled writes were skipped). Append without Enter → 4 tracker tests fail.
     The session has no Evict or Clear, so there is no transition to cover there.
   - **Rec 4 not done.** `CollectionSupport` holds per-session statements (tenant route or schema) and ownership, so caching it is not a small change.
   - **Own profile.** No sampling profiler was run. Attribution is by subtraction only: dirty check about 15 ns per order, cascade visit about 6 ns per order, a fixed 35–40 ns. I found no further cheap internal change.
3. **Gate.** Write benchmarks ran base/head in ABBA order (4 runs, 3 launches each). No row got worse beyond noise. The resolution is about ±10% per row: the controls moved up to 28% between rounds of the same side. One exception in the in-run ratios: LoadModifyFlush head round 2 (1.107 against base 0.996 and 1.024), one round of four; its allocation fell 0.31 KB. Tables are in note 0013.
4. Note 0013 written. The plan line and the 0009 pointer are added.

**Before → after (P50):**

| Row | Before | After |
|---|---:|---:|
| Orders | 146.88 ns / 6,537 ns / 63,516 ns | 70.90 ns / 1,907 ns / 22,132 ns |
| Customers | 48.89 ns / 1,621 ns / 15,521 ns | 38.78 ns / 656 ns / 6,474 ns |
| Lines | 50.16 ns / 1,719 ns / 17,162 ns | 42.25 ns / 831 ns / 8,494 ns |
| CleanFlush.TorporFlush | 147.2 ns | 70.61 ns |

`CheckedWriteLookahead.FirstWrite` went +2%, +17% and +11%. Its path did not change, and it had already moved +11% at the rec-1 commit, so I read this as noise in single runs.

## Reviews

`backend-reviewer`: APROVADO COM RESSALVAS. Both points (a doc comment stacked on the wrong method, a static method in the middle of the class) are fixed in 6680c81. The architecture and blind reviews were not run, as instructed.

## Final verification (on 5358c50)

- `dotnet csharpier check .`: exit 0, 939 files checked.
- `dotnet build Torpor.slnx -c Release --no-incremental`: exit 0, 0 warnings, 0 errors.
- `dotnet test --solution Torpor.slnx -c Release`: exit 0; total 3900, failed 0, succeeded 3545, skipped 355. The skipped tests are the Native AOT scenarios, which need TORPOR_TEST_PG.
- `dotnet pack Torpor.slnx -c Release --no-build -o ~/pack`: exit 0, 7 packages.
- `scripts/test-npgsql-aot.sh`: exit 0; 361/361 passed; 0 `IL####` warnings in its output.

## Not done or not verified

- Native AOT benchmark runs.
- A sampling profile of the remaining cost.
- Recommendation 4.
- A tenant-scoped clean-flush row (no such entity in the benchmark suite).
- The in-memory runs had one run per commit, not several rounds.
