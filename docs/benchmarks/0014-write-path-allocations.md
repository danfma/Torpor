# Benchmark 0014: what a many-write flush allocates per entity

Note 0009 (finding 2) saw `InsertMany` and `UpdateMany` at 100 entities look slower between `f0588e9`
and `96a6ec4` (+11% to +33% P50, inside a run whose resolution was about 15%) and allocate about
494 B and 813 B more per order, and never isolated the cause. Recommendation 5 asked to profile them
and to add the unversioned write gate that ADR-0010 asked for. This note re-measures the write path
on today's `main` (`71a446e`) by what is exact, allocated bytes, attributes them phase by phase
without a database, removes what is avoidable, adds the unversioned gate, and measures each change
against the commit before it.

Written on 2026-12-08. **Development notes, not a public claim.**

**Read this first.**

- Torpor's own allocation in a many-write flush is already near its floor, and most of what a write
  allocates in the benchmarks is not Torpor's. Per new order, on `main`: 528 B to track it (the entry
  table's arrays and dictionary growing by doubling), 21 B in the collection cascade pass, 24 B
  accepting it; binding it into real Npgsql commands then allocates 2,152 B (the driver's command
  and nine `NpgsqlParameter<T>`). Per modified order: Torpor's own 120 B, then 1,056 B in Npgsql.
  Planning (the flush cursor, the dirty check) and binding allocate nothing of Torpor's.
- Two avoidable allocations were found, removed and pinned by tests: a zero-length snapshot array
  per accepted new owner (24 B per new order) and a `List` of every checked write of a batch (120 B
  per modified, versioned order, the `StaleWriteChecks` list note 0009 suspected). `InsertMany` at 100
  allocates 296.2 KB before and 293.9 KB after (−23 B per order), `UpdateMany` at 100 344.4 KB and
  332.4 KB (−121 B per order); the unversioned rows, the get by id, the load-modify-flush and the
  clean-flush rows do not move.
- This does not explain the +494 B and +813 B of note 0009: the old base was not rebuilt, so the
  attribution is of today's code only. Of today's 2,984 B per inserted order and 3,473 B per updated
  one, Torpor's controllable share in the flush is about 570 B and 120 B before the two changes and
  about 550 B and 0 B after; the rest is Npgsql's objects, the loads of the update benchmark and the
  benchmark's own order objects.
- Time: no speed-up is claimed. The controls, whose code did not change, move by −3% to +8% between
  sides and by up to 19% between rounds of the same side on this machine.
- The unversioned gate exists now: `UnversionedUpdateMany` and `UnversionedLoadModifyFlush`, over an
  entity the benchmark owns. Torpor allocates 2,070 B per tag updated in a flush of N against 3,140 B
  for hand-written Npgsql doing the same loads and writes.

## Machine and method

| Item | Value |
|---|---|
| Machine | Apple M1 Pro, 10 cores, 16 GB, macOS 26 (Darwin 25.6), shared with other work; nothing of mine ran during a measurement; other load was not measured |
| PostgreSQL | `postgres:17-alpine` in Docker Desktop 29.10.1, limited to 2 CPUs and 2 GiB, a fresh container per run (`scripts/run-benchmarks.sh`) |
| .NET | runtime 10.0.15, SDK 11.0.100, Arm64 RyuJIT (JIT only; Native AOT not run); BenchmarkDotNet `MemoryDiagnoser` |
| Job | baseline: `--job short`; gate: `--launchCount 3 --maxIterationCount 20` |
| Pinning | none: macOS has no `taskset` |

The gate ran four times, base and head alternating (base, head, head, base), decided before the
first run, each run a full `scripts/run-benchmarks.sh` in its own worktree (about 28 minutes each).
Base is `4ce64e7` (today's `main` plus the benchmark rows and the probe, no production change),
head is `16e054e`:

```bash
scripts/run-benchmarks.sh --filter '*InsertMany*.Torpor' '*InsertMany*.EfCoreCompiled' \
  '*UpdateMany*.Torpor' '*UpdateMany*.EfCoreCompiled' '*LoadModifyFlush*.Torpor' \
  '*LoadModifyFlush*.DapperAot' '*GetById*.Torpor' '*GetById*.DapperAot' \
  '*UnversionedUpdateMany*' '*UnversionedLoadModifyFlush*' '*CleanFlushMatrix*' \
  '*CleanFlushBenchmarks.Torpor*' --launchCount 3 --maxIterationCount 20
```

**What each benchmark writes.** None of the entities is tenant-scoped (the sample maps no tenant
entity in the benchmark registry).

| Benchmark | Entity written | Version | Collection | Other |
|---|---|---|---|---|
| `InsertMany` | N new `Order` | `int`, checked on update and delete | owns `Lines` (cascade all, delete orphans) | nullable many-to-one customer, `Money` component, three value converters |
| `UpdateMany`, `LoadModifyFlush` | `Order`, loaded by id, notes changed | as above (an `UPDATE` with a version predicate, its rows checked) | as above | one changed column |
| `UnversionedUpdateMany`, `UnversionedLoadModifyFlush` (new) | `OrderTag`, loaded by id, label changed | none | none | no reference; a key and one text column |

## Step 1: the baseline on `main`

Allocated bytes of Torpor and of the unchanged contenders on `main` plus the benchmark rows (`9de4148`,
no production change), `--job short`, and the same from the base side of the gate (two rounds, three
launches each). Bytes per entity are the difference between the counts at 100 and at 10, divided by
90, so the fixed cost of the session is out of it.

| Row | allocated at 10 / 100 (gate base, mean of 2 rounds) | per entity |
|---|---|---:|
| InsertMany.Torpor | 33.98 KB / 296.22 KB (short job: 33.98 / 297.01) | 2,984 B |
| InsertMany.EfCoreCompiled | 141.59 KB / 1352.03 KB | 13,772 B |
| UpdateMany.Torpor | 39.14 KB / 344.36 KB (short job: 39.2 / 344.38) | 3,473 B |
| UpdateMany.EfCoreCompiled | 130.74 KB / 1260.30 KB | 12,852 B |
| UnversionedUpdateMany.Torpor | 23.84 KB / 205.75 KB | 2,070 B |
| UnversionedUpdateMany.TorporPerCommand | 26.80 KB / 237.21 KB | 2,394 B |
| UnversionedUpdateMany.HandWrittenNpgsql | 31.52 KB / 307.48 KB | 3,140 B |

Single operations (no `[Params]`): `LoadModifyFlush.Torpor` 7.15 KB (`DapperAot` 5.3 KB),
`UnversionedLoadModifyFlush.Torpor` 5.05 to 5.18 KB (hand-written Npgsql 3.9 KB).

The update rows include the N loads (a get by id each), which the flush does not own. The short-job
times were 3.0 ms for `InsertMany` at 100 and 40 ms for `UpdateMany` at 100; this machine's round
trips to the container are about 0.4 ms each, so those rows are dominated by them.

## Step 2: where the bytes are, without a database

`tests/Torpor.Allocations.Tests` (its own project since review round 1) measures
`GC.GetAllocatedBytesForCurrentThread()` around each phase of one flush of N new entities and of N
modified entities, over the scripted
driver of that project (no Docker, the same number on every run, on both target frameworks). The
probe calls the session's own private steps (`[UnsafeAccessor]`, no reflection, nothing in the
product changed), in the order `Flush` does: `BeginFlush` and the cascade pass; the cursor finding
every write (the dirty check of an update included); `PrepareWrite` of each (the parameters, the
statement text); the session's write step; `AcceptWrites`. Each phase runs on a session of its own
after four warm-up flushes, as the smallest of three runs, so one-time costs (JIT, the statement
text of each changed column set, caches) are out. The scripted driver's own batch command (92.7 B)
is measured separately and subtracted; binding is also measured into real `NpgsqlBatchCommand`s
through `NpgsqlParameterBinder`, with Npgsql's empty command measured alone. The `Order` is the
benchmarks' (`Ordering.Domain`), the `Tag` is the shape of the new unversioned entity. For the
update shapes the entities are written once, accepted and then changed, so loading is outside.

Bytes per entity, `(N=100 − N=10) / 90`, on `4ce64e7` (no production change):

| Phase | Order insert | Order update | Tag insert | Tag update | Verdict |
|---|---:|---:|---:|---:|---|
| Add (tracking) | 528.2 | (loaded: outside) | 245.2 | (loaded) | inherent to the design: the entry table's five parallel arrays and its dictionary growing by doubling; the table alone is 24,864 of the 25,152 B of 100 tag adds. An order's extra 283 B is its larger snapshot in the same arrays and the bag attached to it (about 64 B by note 0009, not measured apart) |
| Cascade pass + `BeginFlush` | 20.7 | 0 | 0 | 0 | by reading, the growth of the pass's list of touched bags; not isolated; per new owner only |
| Plan (cursor, `PendingWrite`, dirty check) | 0 | 0 | 0 | 0 | nothing allocates |
| Bind into no-op parameters (`ColumnSet`, converters, statement text) | 0 | 0 | 0 | 0 | nothing allocates: no boxing, closure or string per write |
| Bind into real Npgsql commands | 2,152 | 1,056 | 656 | 656 | the driver's: a 104 B command and 228 to 276 B per bound value (9, 4, 2 and 2 values); `NpgsqlParameterBinder.Add` costs exactly what `new NpgsqlParameter<T>` costs (2,224 B for 9 `Guid`s either way) |
| Assembly of the batch, checks, execute (scripted driver excluded) | 0 | **120.3** | 0 | 0 | **avoidable**: the `List` of checked writes, doubling with the batch |
| Accept (snapshot capture, generated-version acceptance) | **24.0** | 0 | 0 | 0 | **avoidable**: a zero-length snapshot array per accepted new owner |
| Guards, implicit transaction | 0 | 0 | 0 | 0 | nothing allocates |
| The scripted driver's batch command | 92.7 | 92.7 | 92.7 | 92.7 | not Torpor's (a real driver allocates its own, row above) |

Fixed per flush (the session's, `N = 1`): `Flush` 400 B for one new order and 448 B for one modified
order (128 B of each the scripted driver's), 184 B and 112 B for a tag. The 336 B of the update's
cascade are, by reading, the pass object and its two lists, created with the first flush of a session
that owns collections; they are per session, not per entity, and were not touched.

Cross-checks: the whole `Flush` equals its write step plus its accept at every N (the residual, the
guards and the implicit transaction, is 0);
the same table on `net11.0` has the same bytes (the pins pass on both); the driver-excluded rows
agree with the benchmarks' allocation differences (below).

## Step 3: what was removed

One change per commit, no public API, no change of SQL, statement order, batch boundaries or of
what a failed flush restores. Each test failed first, for the reason it states.

1. **`bba70b6`: a zero-length snapshot for every empty collection.** `PersistentBag.Copy` allocated
   `new T[0]` (24 B) for each accepted owner whose collection was empty, the usual state of a new
   order; the orphan snapshot is only read through a span. An empty collection now copies to the
   shared empty array. Pin: `FlushingNewOrdersAllocatesOnlyTheCascadePassOfTheirCollectionPerOrder`,
   red first with "Expected to be within 8 of 20,7 but found 44,71111111111111". Order insert, own
   bytes per order: 44.7 → 20.7.
2. **`16e054e`: the checked writes of a batch live in a pooled array.** `BatchWriteChecks` kept a
   `List<CheckedWrite>` (120 B per write once doubled, so about 50 to 60 B per entry, by arithmetic)
   for every write whose rows or generated version are checked, which every flush of versioned
   updates paid. They now live in an array rented from `ArrayPool<CheckedWrite>.Shared`, grown by
   renting a larger one, and given back (cleared) by the execution once the batch is verified. The
   remembered writes, their order and their verification are unchanged. Pin:
   `FlushingModifiedOrdersAllocatesNothingPerOrderBecauseTheirWritesAreChecked`, red first with
   "Expected to be within 8 of 0 but found 120,26666666666667". `BatchWriteChecksTests` (new) checks
   that 40 checked writes, more than the first array holds, are verified in order, each against its
   own command's affected rows; with the copy in `Grow` removed it fails ("Expected to be 40").
   Order update, own bytes per order: 120.3 → 0.
   **Review round 1 (the array's ownership).** The struct travels by value, so a copy released after
   the owner's would return the same array twice and two flushes would share it. Now the owner's
   local is the one emptied (`VerifyAndRelease(ref checks)`, in `WriteExecution`), `Release` also
   clears the flags and is idempotent, the members that only write array elements are `readonly`
   (`Note` and `Release` are the only ones that change which array the struct holds), and
   `AtomicBatch` and `BatchInTransaction` release in a `finally` that also covers a throw from the
   driver, from reading the versions, from `RequireNoCheckedWrite` and a cancellation, and `Fill`
   releases when a converter throws. `CheckedBatchExecutionTests`: a stale write in a batch in a
   transaction throws `StaleObjectStateException` as before and a later batch verifies its own
   writes; a driver failure rethrows the original exception in both executions; and a batch run
   *while another is being verified* does not share its array. Mutation: verifying through a copy
   (no `ref`) plus the `finally` release returns the array twice, and the last test (and the async
   stale-write one) fail; a double return is observable only through such a re-entrant run, since
   the pool is not reachable from a test.

Both are pinned permanently by `WriteAllocationTests`, which measures through `Add` and `Flush` only
(public seams, over the scripted driver of `Torpor.Tests`, linked rather than copied), runs one test at a
time, and sets `TieredCompilation` and `TieredPGO` off in the project so that the pins measure fully
optimized code on every run, whenever the tiering would have promoted a method. It asserts, per
entity and with a tolerance
of 8 B, Torpor's own flush bytes (the whole `Flush` minus the scripted driver's commands) for new
orders (20.7), modified orders (0), new tags (0) and modified tags (0), and the tracking bytes of an
order (528.2) and a tag (245.2) with 5%. When a mapping gains a column the snapshot grows and the
tracking pins move: re-measure with `WriteAllocationReport` (an `[Explicit]` test that prints the
table above and, unlike the pins, reaches into the session's private steps and into Npgsql, so a
rename breaks it and not the gate) and update them, do not widen the tolerance; each pin's message
says so.

After, bytes per entity (the rows that moved; everything else is as in step 2): Order insert `Flush`
137.4 → 113.4, of which the driver's 92.7 and the cascade's 20.7; Order update `Flush` 213.0 → 92.7,
all of it the driver's.

## Step 4: the gate ADR-0010 asked for

`UnversionedUpdateManyBenchmarks` (N = 10, 100) and `UnversionedLoadModifyFlushBenchmarks` write
`OrderTag`, an entity the benchmark project owns (`Tags/OrderTag.cs`; its own mapping through the
generator and its own session factory, so that the order rows keep the catalog they were measured
with, its own `order_tags` table created and seeded by `BenchmarkDatabase`, 1,000 rows). The
Ordering sample has no unversioned entity that can change (an `OrderLine` has nothing to change), and
it was not touched. Each benchmark has Torpor, a control in the same run that cannot move with the
change under test (Torpor's per-command flush, `UnversionedUpdateMany` only; hand-written Npgsql,
one `SELECT` and one `UPDATE` per tag, no library), and the host verifies before measuring that each
contender stores the new labels (`// Verified: ... stores the new label of one tag and of 10 tags`).
It does not count the `UPDATE`s the way `UpdateAudit` does for orders (the audit trigger is on
`orders`). `--job dry` produced results for all eight new rows.

## Step 5: the gate

**Which code the gate measured.** The four runs are of `4ce64e7` against `16e054e`, before review
round 1.
In both, the new `OrderTag` mapping shared the Torpor session factory of the order rows (one more tracker
slot per session, about 8 B, on both sides, so the comparison is unaffected); since round 1 the tag
stores have a factory of their own and the order rows are back to the catalog earlier notes measured.
The round also changed how the checked-writes array is released (on failure paths too, and through the
owner's local); the gate was not re-run for it, the probe was: its table on the final code has the
same bytes in every cell as the one above.

P50 per round, base `4ce64e7` against head `16e054e`, rounds in run order (base, head, head, base);
"head / base" is the sum of the head rounds over the sum of the base rounds. Allocated bytes are the
BenchmarkDotNet figure of each round.

| Row | base r1 | head r1 | head r2 | base r2 | head / base | allocated base → head |
|---|---:|---:|---:|---:|---:|---|
| InsertMany.Torpor [10] | 736.7 μs | 765.6 μs | 805.5 μs | 725.0 μs | +7.5% | 33.98 KB → 33.75 KB |
| InsertMany.EfCoreCompiled [10] (control) | 1.647 ms | 1.797 ms | 1.708 ms | 1.681 ms | +5.3% | 141.24 / 141.95 → 141.55 / 142.88 KB |
| InsertMany.Torpor [100] | 3.273 ms | 2.770 ms | 2.956 ms | 2.748 ms | −4.9% | 296.2 → 293.9 KB |
| InsertMany.EfCoreCompiled [100] (control) | 4.784 ms | 5.062 ms | 5.038 ms | 5.076 ms | +2.4% | 1351.96 / 1352.1 → 1348.8 / 1351.96 KB |
| UpdateMany.Torpor [10] | 4.515 ms | 5.097 ms | 4.288 ms | 4.277 ms | +6.7% | 39.08 / 39.2 → 37.78 / 37.79 KB |
| UpdateMany.EfCoreCompiled [10] (control) | 4.573 ms | 5.109 ms | 4.495 ms | 4.470 ms | +6.2% | 130.52 / 130.95 → 130.94 / 130.95 KB |
| UpdateMany.Torpor [100] | 37.58 ms | 40.24 ms | 35.73 ms | 36.45 ms | +2.6% | 344.34 / 344.37 → 332.28 / 332.43 KB |
| UpdateMany.EfCoreCompiled [100] (control) | 40.02 ms | 41.34 ms | 39.33 ms | 37.51 ms | +4.0% | 1260.27 / 1260.33 → 1260.18 / 1260.66 KB |
| LoadModifyFlush.Torpor | 826.6 μs | 777.8 μs | 748.2 μs | 757.3 μs | −3.7% | 7.13 / 7.17 → 7.07 / 7.16 KB |
| LoadModifyFlush.DapperAot (control) | 791.4 μs | 782.9 μs | 740.8 μs | 771.8 μs | −2.5% | 5.24 / 5.33 → 5.33 KB |
| GetById.Torpor | 341.1 μs | 327.0 μs | 335.2 μs | 328.4 μs | −1.1% | 5.1 → 5.1 KB |
| GetById.DapperAot (control) | 340.7 μs | 341.0 μs | 331.2 μs | 328.9 μs | +0.4% | 3.88 → 3.88 KB |
| UnversionedUpdateMany.Torpor [10] | 4.012 ms | 3.835 ms | 3.701 ms | 3.849 ms | −4.1% | 23.8 / 23.88 → 23.87 / 23.91 KB |
| UnversionedUpdateMany.TorporPerCommand [10] (control) | 7.043 ms | 6.684 ms | 6.740 ms | 6.674 ms | −2.1% | 26.75 / 26.86 → 26.85 / 26.86 KB |
| UnversionedUpdateMany.HandWrittenNpgsql [10] (control) | 7.788 ms | 7.569 ms | 7.138 ms | 7.414 ms | −3.3% | 31.45 / 31.59 → 31.49 / 31.59 KB |
| UnversionedUpdateMany.Torpor [100] | 33.68 ms | 37.15 ms | 33.26 ms | 33.34 ms | +5.1% | 205.73 / 205.77 → 205.72 / 205.81 KB |
| UnversionedUpdateMany.TorporPerCommand [100] (control) | 63.21 ms | 74.40 ms | 61.37 ms | 62.59 ms | +7.9% | 237.2 / 237.23 → 237.12 / 237.2 KB |
| UnversionedUpdateMany.HandWrittenNpgsql [100] (control) | 74.50 ms | 80.43 ms | 70.35 ms | 72.60 ms | +2.5% | 307.4 / 307.56 → 307.46 / 307.5 KB |
| UnversionedLoadModifyFlush.Torpor | 743.5 μs | 746.9 μs | 706.8 μs | 741.3 μs | −2.1% | 5.05 / 5.09 → 5.18 / 5.18 KB |
| UnversionedLoadModifyFlush.HandWrittenNpgsql (control) | 726.6 μs | 741.8 μs | 734.3 μs | 742.1 μs | +0.5% | 3.85 / 3.96 → 3.86 / 3.96 KB |

The clean-flush rows of note 0013, 0 B allocated on both sides in every round; medians of the two
rounds per side, base → head: `CleanFlushBenchmarks.TorporFlush` 46.66 → 47.36 ns (+1.5%);
`CleanFlushMatrix` orders at 1 / 100 / 1000 entities 46.77 ns / 1.353 μs / 16.29 μs → 47.64 ns /
1.416 μs / 16.61 μs (+1.9%, +4.6%, +2.0%), customers 37.06 ns / 601.4 ns / 4.857 μs → 37.64 ns /
612.4 ns /
4.884 μs (+1.6%, +1.8%, +0.6%), lines 39.33 ns / 666.9 ns / 6.281 μs → 39.29 ns / 679.4 ns / 6.284 μs
(−0.1%, +1.9%, 0.0%). A clean flush runs neither changed method (it writes nothing and accepts no
collection), and the rounds of one side differ by up to 5.8% (orders at 100: 1.456 and 1.376 μs on head),
so the small positive shift on every row is read as the two builds' processes, not as a code effect.

**Allocation.** The rows the two changes touch moved by what the probe predicted: `InsertMany` −0.23
KB at 10 and
−2.3 KB at 100 (24 B per order); `UpdateMany` −1.3 KB at 10 and −12.0 KB at 100 (120 B per order).
The unversioned rows, the controls, the get by id and the clean flush did not move beyond the
run-to-run variation of the same side's rounds (for example `EfCoreCompiled` `InsertMany` [10]: 141.24
and 141.95 KB on base, 141.55 and 142.88 KB on head). One row shows head above base:
`UnversionedLoadModifyFlush.Torpor`, 5.18 KB on both head rounds against 5.05 and 5.09 KB on base.
It is not read as a rise: the same row measured 5.18 KB on the unchanged base in the `--job short`
baseline, its flush does not touch either change (a single write, no collection, no check), and the
probe's bytes for one tag update are identical on both commits (112 B at N = 1, 1,128 B at 10).

**Time.** In-run ratios of Torpor to its control, per round (base r1, head r1, head r2, base r2):

| Torpor / control | base r1 | head r1 | head r2 | base r2 |
|---|---:|---:|---:|---:|
| InsertMany [10] / EfCoreCompiled | 0.447 | 0.426 | 0.472 | 0.431 |
| InsertMany [100] / EfCoreCompiled | 0.684 | 0.547 | 0.587 | 0.541 |
| UpdateMany [10] / EfCoreCompiled | 0.987 | 0.998 | 0.954 | 0.957 |
| UpdateMany [100] / EfCoreCompiled | 0.939 | 0.973 | 0.909 | 0.972 |
| LoadModifyFlush / DapperAot | 1.044 | 0.993 | 1.010 | 0.981 |
| GetById / DapperAot | 1.001 | 0.959 | 1.012 | 0.998 |
| UnversionedUpdateMany [10] / HandWritten | 0.515 | 0.507 | 0.518 | 0.519 |
| UnversionedUpdateMany [100] / HandWritten | 0.452 | 0.462 | 0.473 | 0.459 |
| UnversionedLoadModifyFlush / HandWritten | 1.023 | 1.007 | 0.963 | 0.999 |

Head round 1 was slow for the update rows, controls included (for example `UpdateMany.Torpor` [10]:
5.10 ms
on head round 1, 4.29 ms on head round 2; its control 5.11 and 4.50 ms), which is why the sums above
reach +7% for rows whose code did not change. The ratios overlap between the sides on every row, so
**no row got worse beyond the spread, and no time gain is claimed**: the 120 B per update the change
removes is a few hundred nanoseconds of a 400 μs round trip. `InsertMany` [100] at −4.9% (ratio
0.547 and 0.587 on head against 0.684 and 0.541 on base) is one round of four apart, not a result.

## What remains, and why it is inherent

- **Tracking, 528 B per new order and 245 B per new tag.** The entry table keeps an entity, a snapshot,
  a state, an id and a flag in parallel arrays, and a dictionary by id, each doubling from 4: the
  arrays and the dictionary of 100 entries cost 2.5 times what 100 slots hold. Not avoidable without
  changing the table (the id array duplicates the dictionary's key; the state and flag arrays could
  be packed; a capacity hint would need an API). That is a design change with a read-path cost, not
  an allocation to remove, and it is the largest part of what Torpor controls.
- **The cascade pass, 21 B per new order**, and **336 B per session** for the pass and its two lists.
- **Npgsql, 2,152 B per inserted order, 1,056 B per updated one.** One `NpgsqlParameter<T>` per bound
  value and the batch command; Torpor's binder adds nothing to them (measured).
- **The loads of the update benchmarks** (about 2.3 KB per order, 1.4 KB per tag by difference with
  the flush: hydration, a command and a reader per get by id); not part of the write path and not
  attributed here.
- **About 260 B per inserted order** of the benchmark's 2,984 B is not attributed: by reading, the
  benchmark's own `NewOrders.Create` (the order object and its `List<OrderLine>`) and the async
  flush's state machine. Not measured.
- **Not measured:** the asynchronous flush apart from the sum of the benchmarks (its state machines
  are per flush, not per entity, by reading); Native AOT; a database-generated version
  (`Customer`, `ReturningReader` path) through the probe; tenant-scoped entities.
- **Not explained:** note 0009's +494 B and +813 B against `f0588e9`. Today's per-entity floor
  leaves no unexplained Torpor allocation, so the gap is probably what the phases since then added
  to the entity itself (the customer key and its parameter, the cascade bag, the version predicate's
  two parameters), which are inherent to the features; the old base was not rebuilt to confirm it.

## Reproduce

```bash
# the attribution table, no database (net10.0 and net11.0 give the same bytes)
dotnet test --project tests/Torpor.Allocations.Tests -c Release -f net10.0 \
  --treenode-filter "/*/*/WriteAllocationReport/*" -- --output Detailed   # [Explicit]: print to stderr
dotnet test --project tests/Torpor.Allocations.Tests -c Release   # the pins
dotnet test --project tests/Torpor.Tests -c Release   # BatchWriteChecksTests, CheckedBatchExecutionTests

# the gate: base and head in two worktrees, alternating base, head, head, base
git worktree add ~/torpor-base 4ce64e7   # base: the benchmark rows and the probe, no production change
# in each tree, per round:
scripts/run-benchmarks.sh --filter '*InsertMany*.Torpor' '*InsertMany*.EfCoreCompiled' \
  '*UpdateMany*.Torpor' '*UpdateMany*.EfCoreCompiled' '*LoadModifyFlush*.Torpor' \
  '*LoadModifyFlush*.DapperAot' '*GetById*.Torpor' '*GetById*.DapperAot' \
  '*UnversionedUpdateMany*' '*UnversionedLoadModifyFlush*' '*CleanFlushMatrix*' \
  '*CleanFlushBenchmarks.Torpor*' --launchCount 3 --maxIterationCount 20
# then scripts/compare-benchmarks.sh over a folder laid out as {base,head}/round-N/
```
