# Benchmark 0013: the flush with nothing to write

Note 0009 (finding 1) confirmed one CPU regression: a flush with nothing to write, which every
auto-flush before a query pays, went from 24.02 ns to 85.78 ns for one tracked order between
`f0588e9` and `96a6ec4`. This note re-measures it on today's `main` (`a48588a`), applies
recommendations 1 and 2 of note 0009 one commit at a time, and measures each commit against the one
before it.

Written on 2026-12-08. **Development notes, not a public claim.**

**Read this first.**

- On today's `main` the regression is larger than note 0009 measured: 146.9 ns for one order (not
  85.78) and about 65 ns per further order, 42 ns of it the cascade pass (note 0009: 19 ns).
- After the two changes: 70.9 ns for one order and about 22 ns per further order (−52% at one
  order, −65% at 1000). Sessions without a collection-owning type (customers, lines) are 51% to 60%
  faster at 100 and 1000 entities. No allocation before or after.
- The write benchmarks (InsertMany, UpdateMany, load-modify-flush, get by id) show no change beyond
  this run's noise, which is about ±10% per row.
- What remains of a clean flush of N orders: the dirty check of each order (about 15 ns, the
  generated `Changes` over six fields with the domain's equality), the cascade visit of each order
  (about 6 ns), and a fixed 35 to 40 ns.

## Machine and method

| Item | Value |
|---|---|
| Machine | Cloud sandbox, Linux arm64, 8 vCPU, 16 GB, the sandbox note 0009 used |
| PostgreSQL | `postgres:17-alpine` in Docker, 2 CPUs, 2 GiB, a fresh container per run (`scripts/run-benchmarks.sh`) |
| .NET | runtime 10.0.15, Arm64 RyuJIT (JIT only; Native AOT not run); BenchmarkDotNet `MemoryDiagnoser` |
| Job | `--launchCount 3 --maxIterationCount 20`, as note 0009 |
| Pinning | every run under `taskset -c 0-3`; builds and tests ran on cores 4 to 7 only while the in-memory runs were going, never during the write-benchmark gate |

`scripts/run-benchmarks-cloud.sh --compare` needs `sbx`, which this sandbox lacks, so its
in-sandbox part was done by hand, as in notes 0009 and 0012: one git worktree per commit, each run a
full `scripts/run-benchmarks.sh`. The in-memory set ran once per commit (three launches each):

```bash
scripts/run-benchmarks.sh --filter '*CleanFlushMatrix*' '*CleanFlushBenchmarks.Torpor*' \
  '*CascadePass*' '*CheckedWriteLookahead*' --launchCount 3 --maxIterationCount 20
```

The write-benchmark gate ran four times, base and head alternating (base, head, head, base), decided
before the first run:

```bash
scripts/run-benchmarks.sh --filter '*InsertMany*.Torpor' '*InsertMany*.EfCoreCompiled' \
  '*UpdateMany*.Torpor' '*UpdateMany*.EfCoreCompiled' '*LoadModifyFlush*.Torpor' \
  '*LoadModifyFlush*.DapperAot' '*GetById*.Torpor' '*GetById*.DapperAot' \
  --launchCount 3 --maxIterationCount 20
```

### The benchmark changes (before any measurement)

1. **The seed.** Since `SeedChildren`, orders 201 to 400 hold a customer key, so the cascade-pass and
   lookahead benchmarks at 1000 orders hydrated 200 non-null keys and compared one more non-null
   field per order: other work than note 0009 measured. The seed now has 1,400 orders, and the
   in-memory benchmarks load the 1,000 from `SeedOrders.FirstChildlessRow` (401), which hold no line
   and no customer, as the orders of note 0009 did. 900 customers that no order points to were added
   for the next benchmark. The end-to-end rows read and write the same rows as before; the `orders`
   table is 400 rows longer.
2. **`CleanFlushMatrixBenchmarks`** (new): the clean flush of 1, 100 and 1000 loaded, unchanged
   entities of one shape: orders (versioned, own a collection, so the cascade pass runs), customers
   (database-generated version, no collection) and lines (no version, no collection, a many-to-one).
   The sample maps no tenant-scoped entity, so the tenant ownership scan is not in it (note 0009
   measured it apart: about 2.4 ns per tenant-owned entry).

Base for every table below is `b6eb123` (today's `main` plus these benchmark commits, no production
change).

## The changes

1. **`7bde747`, recommendation 1: skip the cascade visit of an untouched bag.** `main` already tested
   `PersistentBag { Modified: false }` in its membership check, but only after two generic interface
   calls per collection per owner (`ICollectionLoaders.Collection<TChild>` and
   `ICascadeTrackers.MembersOf<TChild>`, the second of which creates the child's tracker), then
   `OwnBag`. `CollectionCascadePass.Visit` now returns first when the owner is loaded and its field
   holds its own bag, of this session's loader (`ICollectionLoaders.Holds`, a reference comparison),
   unmodified and never read. An unread bag has no member, so the tenant membership verification has
   nothing to check either. The test sits in the pass rather than in the generated
   `CascadeCollections` that note 0009 proposed: the same test, without changing the generated
   contract. A replaced, shared or foreign list still takes the full visit and is refused or
   rebound as before.
2. **`441b111`, recommendation 2: per-tracker counts of new and removed entries.**
   `EntityEntryTable` counts its `New` and `Removed` entries. Every state change goes through four
   table methods (`Append`, `SetState`, `MarkLoaded`, `Forget`), and each leaves the old state's count
   and enters the new one's. So the counts follow every transition by construction: Add, Delete,
   take back a pending Add, cancel a Delete, insert/delete marked, flush accepted, flush rejected
   (restored), staged rows published (they enter as loaded). The session has no Evict or Clear. The
   insert and delete steps of `NextWrite` and `HasWrite` return at once for a tracker whose count is
   zero. A clean flush now scans each tracker once, for the updates.

Not done: **recommendation 4** (cache `CollectionSupport` in `CompiledEntity`). The support holds the
session's statements (which differ by tenant route and schema) and the tracker's ownership (per
session for column tenancy), so a cache would need a key per route and ownership. That is not small,
and note 0009 expected no measurable time from it.

### Tests and mutations

- `CollectionCascadeTests`: `TheUnreadCollectionOfALoadedParentSharedWithAnotherLoadedParentThrowsAtTheFlush`,
  `TheUnreadBagOfADisposedSessionPutBackOnALoadedParentIsReboundByTheFlush`,
  `TheUnreadCollectionOfALoadedParentReplacedByAPlainListThrowsAtTheFlush` (the existing
  `ReplacingTheFieldOfADeleteOrphansCollectionThrows` covers a read bag). All three pass with the fast
  path switched off, which is `main`'s behaviour. Mutations, each built (0 errors) and run: no owner
  test → the shared-bag test fails; no loader test → the foreign-bag test fails; no mode test → at least six
  delete-cascade tests fail.
- `EntityEntryTableTests` (six count tests) were red first against stubbed counts (for example
  `CountsTheNewAndRemovedEntriesItIsGiven`: "Expected to be equal to (2, 1) but received (0, 0)").
  `EntityTrackerWriteStepsTests` (seven tests) check that the tracker still finds each pending write
  after every transition. Mutations, each built and run: no `Leave` in `Forget` → 2 table tests fail;
  no `Leave` in `MarkLoaded` → `AnEntryMarkedLoadedIsNoLongerCountedAsNew` fails (added after this
  mutation first survived); no `Leave` in `SetState` → 3 fail; no `Enter` in `SetState` → 3 table
  and 4 tracker tests fail (a rejected or cancelled write was skipped); no `Enter` in `Append` → 4
  tracker tests fail (an Add was skipped).

## Results: the clean flush and its parts

P50, one run of three launches per commit; "change" is head (`441b111`) against base.

| Benchmark | N | base (`b6eb123`) | + rec 1 (`7bde747`) | + rec 2 (`441b111`) | change |
|---|---|---:|---:|---:|---:|
| CleanFlush.TorporFlush (order 1) | 1 | 147.2 ns | 81.44 ns | 70.61 ns | −52% |
| CleanFlushMatrix.Orders | 1 | 146.88 ns | 79.97 ns | 70.90 ns | −52% |
| CleanFlushMatrix.Orders | 100 | 6,536.94 ns | 2,858.75 ns | 1,906.90 ns | −71% |
| CleanFlushMatrix.Orders | 1000 | 63,515.84 ns | 30,763.77 ns | 22,131.98 ns | −65% |
| CleanFlushMatrix.Customers | 1 | 48.89 ns | 49.49 ns | 38.78 ns | −21% |
| CleanFlushMatrix.Customers | 100 | 1,620.80 ns | 1,556.58 ns | 655.76 ns | −60% |
| CleanFlushMatrix.Customers | 1000 | 15,520.80 ns | 14,919.25 ns | 6,474.12 ns | −58% |
| CleanFlushMatrix.Lines | 1 | 50.16 ns | 50.91 ns | 42.25 ns | −16% |
| CleanFlushMatrix.Lines | 100 | 1,718.56 ns | 1,714.30 ns | 830.77 ns | −52% |
| CleanFlushMatrix.Lines | 1000 | 17,162.01 ns | 17,419.31 ns | 8,494.31 ns | −51% |
| CascadePass.Flush | 1 | 146.78 ns | 78.46 ns | 70.80 ns | −52% |
| CascadePass.CascadePass | 1 | 55.15 ns | 15.64 ns | 15.84 ns | −71% |
| CascadePass.Flush | 100 | 6,507.37 ns | 2,839.56 ns | 1,896.52 ns | −71% |
| CascadePass.CascadePass | 100 | 3,948.10 ns | 519.94 ns | 517.69 ns | −87% |
| CascadePass.Flush | 1000 | 64,174.51 ns | 30,895.71 ns | 21,809.25 ns | −66% |
| CascadePass.CascadePass | 1000 | 42,472.60 ns | 6,094.64 ns | 6,087.09 ns | −86% |
| CheckedWriteLookahead.FirstWrite | 10 | 70.54 ns | 73.64 ns | 71.60 ns | +2% |
| CheckedWriteLookahead.FirstWrite | 100 | 515.66 ns | 573.19 ns | 602.63 ns | +17% |
| CheckedWriteLookahead.FirstWrite | 1000 | 5,847.43 ns | 6,429.64 ns | 6,469.12 ns | +11% |
| CheckedWriteLookahead.FirstWriteAndLookahead | 10 | 252.52 ns | 254.91 ns | 212.20 ns | −16% |
| CheckedWriteLookahead.FirstWriteAndLookahead | 100 | 2,312.46 ns | 2,283.83 ns | 1,873.97 ns | −19% |
| CheckedWriteLookahead.FirstWriteAndLookahead | 1000 | 24,834.66 ns | 25,125.94 ns | 19,699.87 ns | −21% |

Every row allocated 0 B on every commit.

Reading it:

- Rec 1 is the whole cascade-pass gain: 42 ns → 6 ns per order. Customers and lines (no collection)
  do not move with it, as expected.
- Rec 2 removes two of the three scans: about 9 ns per entity for every shape.
- `FirstWrite` is the insert step over N loaded orders followed by the two new ones at the end. Rec 2
  cannot skip it (the tracker has new entries), and rec 1 does not touch its path. It still moved
  +11% at 1000 between base and rec 1, where its code did not change. One run per commit cannot
  resolve less than about ±15% on these rows, so the +11% to +17% on this row are read as noise, not
  a regression. The lookahead rows improve because the lookahead's delete scan is now skipped.
- The order clean flush is 70.9 ns on `main`'s code path against 24.02 ns on `f0588e9` (note 0009,
  same sandbox, other run): it is not back to the pre-Phase-3 cost. The rest is listed below.

## The gate: write benchmarks

P50 per round, base `b6eb123` against head `441b111`, rounds in run order (base, head, head, base).

| Row | base r1 | head r1 | head r2 | base r2 | head / base (sum of P50) | allocated base → head |
|---|---:|---:|---:|---:|---:|---|
| GetById.Torpor | 99.04 μs | 114.4 μs | 98.02 μs | 96.94 μs | +8.4% | 5.09 KB → 5.1 KB |
| GetById.DapperAot (control) | 127.63 μs | 117.8 μs | 100.18 μs | 99.36 μs | −4.0% | 3.88 KB → 3.88 KB |
| LoadModifyFlush.Torpor | 213.9 μs | 216.9 μs | 232.7 μs | 212.2 μs | +5.5% | 7.51 KB → 7.2 KB |
| LoadModifyFlush.DapperAot (control) | 214.8 μs | 211.4 μs | 210.3 μs | 207.2 μs | −0.1% | 5.33 KB → 5.33 KB |
| InsertMany.Torpor [10] | 552.1 μs | 590.2 μs | 573.9 μs | 521.3 μs | +8.4% | 33.79 KB → 33.98 KB |
| InsertMany.EfCoreCompiled [10] (control) | 1,473.0 μs | 1,589.5 μs | 1,635.8 μs | 1,539.2 μs | +7.1% | 142.88 KB → 142.9 KB |
| InsertMany.Torpor [100] | 2,300.0 μs | 2,410.7 μs | 2,249.2 μs | 2,257.9 μs | +2.2% | 296.25 KB → 296.26 KB |
| InsertMany.EfCoreCompiled [100] (control) | 3,408.5 μs | 3,623.3 μs | 3,309.4 μs | 3,359.0 μs | +2.4% | 1351.89 KB → 1351.86 KB |
| UpdateMany.Torpor [10] | 1.380 ms | 1.366 ms | 1.349 ms | 1.331 ms | +0.1% | 39.5 KB → 39.19 KB |
| UpdateMany.EfCoreCompiled [10] (control) | 1.719 ms | 1.717 ms | 1.709 ms | 2.017 ms | −8.3% | 130.38 KB → 130.04 KB |
| UpdateMany.Torpor [100] | 11.735 ms | 11.816 ms | 11.735 ms | 13.193 ms | −5.5% | 344.61 KB → 344.33 KB |
| UpdateMany.EfCoreCompiled [100] (control) | 15.626 ms | 14.955 ms | 14.846 ms | 14.881 ms | −2.3% | 1253.79 KB → 1253.78 KB |

**Resolution.** The controls, whose code did not change, move by −8% to +7% between sides and up
to 28% between rounds of the same side (GetById.DapperAot, base: 127.6 and 99.4 μs). Two rounds per
side cannot resolve a change below about 10% on these rows. The changes save at most a few hundred
nanoseconds per flush, which these rows cannot show.

**Verdict: no row got worse beyond noise.** In-run ratios of Torpor to its control overlap between
sides for every row, with one exception: load-modify-flush head round 2 (1.107 against 0.996 and
1.024 on base; head round 1: 1.026), one round of four. Its allocation went down, not up. GetById's
+8.4% comes from head round 1, where its control was high too (in-run ratio 0.971 against 0.976 on
base round 2). Allocation is unchanged except load-modify-flush (−0.31 KB) and update-many (−0.3 KB).
Those sessions no longer create the `OrderLine` tracker in their first flush: the slow path's
`MembersOf<OrderLine>()` created it. That is probable, not measured apart.

## What remains

- **The dirty check**, about 15 ns per order (orders cost about 22 ns per entity against 6.5 ns for
  customers). It is the generated `Changes`: six `EqualityComparer<T>.Default` comparisons, including
  `Money` (a decimal) and a nullable `DateTimeOffset`. It is the domain's equality, inherent to
  snapshot dirty checking, and not changed here.
- **The cascade visit**, about 6 ns per loaded order: the tracker's loop, `Enter`, the generated
  `CascadeCollections` and the fast-path test.
- **A fixed cost** of 35 to 40 ns per flush (`Customers[1]` 38.8 ns): `BeginFlush`, the guard, the
  cursor over the trackers, `VerifyOwnership`, `AcceptWrites` and the implicit-transaction commit
  test. Not profiled: no sampling profiler was run, and these attributions are by subtraction
  between rows.
- `FirstWrite` still walks every loaded entry before it reaches the new ones (about 6 ns each).
  Keeping the first index of a new entry would remove that, but that path is not the clean flush.
- Native AOT was not run.
