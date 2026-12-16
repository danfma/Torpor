# Benchmark 0011: loading a parent with its children, before any fetch strategy

Phase "fetch strategies", step 1 (baseline, no product change). Today every association is lazy
and loads one by one: a collection runs one `SELECT` per owner (ADR-0009), a many-to-one one `Get`
per distinct target (ADR-0008). This note measures what that costs, in time, allocations and, counted,
round trips and statements, against hand-written Npgsql doing the same work the best known ways.
The after column (batched lazy collections, ADR-0017 slice 2) is in the section at the end of this note.

Measured on 2026-12-08. **Development notes, not a public claim.**

**Read this first.**

- **Round trips decide it, and loopback hides most of them.** Every case below runs against a
  PostgreSQL container on the same host (a lone `Get` of one order takes about 117 µs in this
  sandbox, statement and network included; the cost of a round trip alone was not isolated). Over a real
  network the 1 + M cases pay a larger per-statement latency, so the gaps between "one round trip" and
  "M + 1" below are probably a floor; that is a reading, not a measurement.
- **Torpor's own overhead is small in time and large in allocations.** The hand-written lazy control
  (`NpgsqlLazy`: the same 1 + M statements, no ORM) takes between 0.80 and 1.32 times Torpor's mean in
  the ten cases (it is slower than Torpor in three of them, where one process's spread is wide), and
  allocates 0.22 to 0.73 of what Torpor does (1.6 MB against 5.7 MB for 100 parents of 100 children). The
  M + 1 statements are the cost to attack; the allocation per loaded row is the second.
- **No contender is best everywhere.** One `JOIN` repeats the parent's nine columns on every child
  row and loses to two statements as the children grow (M=100, N=100: 11.2 ms against 5.0 to 5.7).
  The `DbBatch` of two statements is slower than `= ANY($1)` in two round trips in every multi-parent
  case on loopback. Why was not isolated (a guess: the second statement is the heavier subquery form and
  loopback makes the saved round trip cheap); over a network the order may reverse.
- **A one-element `= ANY($1)` is slower than `= $1`.** The first run of case (a) used the array
  form for its single parent and the single-round-trip contenders came out 19 to 36% *slower* than
  Torpor's two round trips. With a scalar parameter they are 5 to 32% faster. The (a) rows below are
  the second run; the first is kept in the log folder named in "Method". An implementation must not
  reach for the array form when it has one key.
- **Dapper and EF Core are not contenders.** The suite's baselines map no collection and no
  association (`Order` alone), so there is nothing to `Include`. Wiring them would be new baseline
  code, not a measurement of what exists; it is left out and recorded here.
- **Single run, one launch.** `--launchCount 1 --warmupCount 5 --iterationCount 12`, once per
  case. The default job needed about two hours; this one 11 minutes. Standard deviations are those
  of the 12 iterations of one process, not of repeated processes, and are not a noise floor.

## Method

- **Sandbox.** The cloud sandbox of the task: Linux arm64, 8 vCPU, 16 GB, .NET 10.0.15 (Arm64 RyuJIT),
  BenchmarkDotNet 0.15.8, `postgres:17-alpine` (PostgreSQL 17.12, aarch64) in Docker limited to 2 CPUs
  and 2 GB, started by `scripts/run-benchmarks.sh`. JIT only (Native AOT is for step 3). Never compare
  these numbers with another machine's.
- **Command.** `scripts/run-benchmarks.sh --filter '*ChildrenOfOneBenchmarks*' '*ChildrenOfManyBenchmarks*'
  '*ParentsOfManyBenchmarks*' --launchCount 1 --warmupCount 5 --iterationCount 12`, then (a) alone again
  after the scalar-parameter correction above. Raw JSON and logs are in the run's
  `BenchmarkDotNet.Artifacts` (not committed).
- **Data** (`SeedChildren`, on top of the 1,000 orders of `SeedOrders`; no other benchmark reads these
  rows): orders 1 to 100 own 10 lines each, orders 101 to 200 own 100 lines each; orders 201 to 300 point
  to 10 customers (ten orders each), orders 301 to 400 to 100 customers (one each).
- **Cases.** (a) `Get` one parent, then load its N children. (b) List M parents by a criteria query
  (`Id.In(...)`, ordered by id), then load each one's N children. (c) List M orders by the same criteria,
  then read each one's customer (a many-to-one), K distinct customers among them. Every contender returns a
  checksum (the sum of the line quantities, or of the customer-name lengths) that the host compares with
  the value the seed implies before anything is measured, so none can skip materialising.
- **Contenders.** `Torpor`: the public session API as the application writes it today (`GetAsync` or
  `Query<Order>()...ListAsync()`, then `InitializeAsync(order.Lines)` per order or `order.Customer` per
  order, a sync lazy load). `NpgsqlLazy`: hand-written, the same one-by-one statements (the control that
  prices Torpor's overhead). `NpgsqlJoin`: one `LEFT JOIN`, grouped in memory. `NpgsqlBatch`: the parents
  and the children in one `DbBatch`, the children's statement repeating the parents' predicate as a
  subquery (`... IN (SELECT id FROM orders WHERE id = ANY($1))`). `NpgsqlAny`: two round trips, the second
  keyed `= ANY($1)` with the ids the first read. All hand-written code reads every column into small
  records and stitches in memory with a dictionary, over `NpgsqlSlimDataSourceBuilder().EnableArrays()`.
- **Counting.** `LoadingVerification` runs each contender once over a data source whose Npgsql command
  log is counted (`StatementCounter`): one `ExecutingCommand` is one round trip and one statement; one
  `ExecutingBatch` is one round trip and as many statements as the batch holds. Never active while
  measuring. `BEGIN`/`COMMIT` are not logged as commands and not counted; none of these cases sends them.
  The counts are in the tables; none is inferred.

## Results

Mean ± the standard deviation of the 12 iterations; allocated bytes per operation; "vs Torpor" is the
ratio of means (below 1 is faster than Torpor today).


**a: Get 1 parent, N=10**

| Contender | Round trips | Statements | Mean ± SD | Allocated | vs Torpor |
|---|---:|---:|---:|---:|---:|
| Torpor | 2 | 2 | 258 µs ± 20 µs | 16.2 KB | 1.00x |
| NpgsqlLazy | 2 | 2 | 220 µs ± 20 µs | 6.1 KB | 0.85x |
| NpgsqlJoin | 1 | 1 | 193 µs ± 9 µs | 4.6 KB | 0.75x |
| NpgsqlBatch | 1 | 2 | 177 µs ± 12 µs | 5.3 KB | 0.68x |

**a: Get 1 parent, N=100**

| Contender | Round trips | Statements | Mean ± SD | Allocated | vs Torpor |
|---|---:|---:|---:|---:|---:|
| Torpor | 2 | 2 | 302 µs ± 14 µs | 85.7 KB | 1.00x |
| NpgsqlLazy | 2 | 2 | 306 µs ± 15 µs | 18.5 KB | 1.01x |
| NpgsqlJoin | 1 | 1 | 287 µs ± 9 µs | 17.0 KB | 0.95x |
| NpgsqlBatch | 1 | 2 | 246 µs ± 18 µs | 17.6 KB | 0.82x |

**b: list M=10 parents, N=10**

| Contender | Round trips | Statements | Mean ± SD | Allocated | vs Torpor |
|---|---:|---:|---:|---:|---:|
| Torpor | 11 | 11 | 1.03 ms ± 16 µs | 99.8 KB | 1.00x |
| NpgsqlLazy | 11 | 11 | 976 µs ± 5 µs | 34.9 KB | 0.95x |
| NpgsqlJoin | 1 | 1 | 351 µs ± 1 µs | 22.0 KB | 0.34x |
| NpgsqlBatch | 1 | 2 | 370 µs ± 5 µs | 22.6 KB | 0.36x |
| NpgsqlAny | 2 | 2 | 277 µs ± 1 µs | 23.5 KB | 0.27x |

**b: list M=10 parents, N=100**

| Contender | Round trips | Statements | Mean ± SD | Allocated | vs Torpor |
|---|---:|---:|---:|---:|---:|
| Torpor | 11 | 11 | 1.58 ms ± 10 µs | 524.3 KB | 1.00x |
| NpgsqlLazy | 11 | 11 | 1.39 ms ± 9 µs | 158.5 KB | 0.88x |
| NpgsqlJoin | 1 | 1 | 1.23 ms ± 6 µs | 149.2 KB | 0.78x |
| NpgsqlBatch | 1 | 2 | 794 µs ± 7 µs | 147.9 KB | 0.50x |
| NpgsqlAny | 2 | 2 | 641 µs ± 3 µs | 148.7 KB | 0.41x |

**b: list M=100 parents, N=10**

| Contender | Round trips | Statements | Mean ± SD | Allocated | vs Torpor |
|---|---:|---:|---:|---:|---:|
| Torpor | 101 | 101 | 8.61 ms ± 58 µs | 850.3 KB | 1.00x |
| NpgsqlLazy | 101 | 101 | 11.37 ms ± 567 µs | 323.4 KB | 1.32x |
| NpgsqlJoin | 1 | 1 | 1.93 ms ± 4 µs | 198.3 KB | 0.22x |
| NpgsqlBatch | 1 | 2 | 1.57 ms ± 16 µs | 196.3 KB | 0.18x |
| NpgsqlAny | 2 | 2 | 989 µs ± 53 µs | 199.4 KB | 0.11x |

**b: list M=100 parents, N=100**

| Contender | Round trips | Statements | Mean ± SD | Allocated | vs Torpor |
|---|---:|---:|---:|---:|---:|
| Torpor | 101 | 101 | 20.83 ms ± 847 µs | 5695.5 KB | 1.00x |
| NpgsqlLazy | 101 | 101 | 16.63 ms ± 592 µs | 1560.1 KB | 0.80x |
| NpgsqlJoin | 1 | 1 | 11.19 ms ± 485 µs | 1466.8 KB | 0.54x |
| NpgsqlBatch | 1 | 2 | 5.70 ms ± 181 µs | 1435.4 KB | 0.27x |
| NpgsqlAny | 2 | 2 | 5.04 ms ± 209 µs | 1449.6 KB | 0.24x |

> **Note (2026-12-11):** the Torpor rows of case (c) below measure the many-to-one before ADR-0022, when it
> loaded on first use, one statement per distinct customer. Since #102 a many-to-one is a `Reference<T, TId>`
> that loads through `InitializeAsync(orders, OrderAssociations.Customer)` (#116) or a query's
> `Fetch(OrderAssociations.Customer)` (`TorporFetch`, #117, not measured yet), one `id = ANY($1)` for all
> the distinct customers. Both `Torpor` and `TorporFetch` send 2 statements (2 round trips) in every shape;
> compare a newer run with NpgsqlAny, not with these rows or NpgsqlLazy.

**c: list M=10 children, K=1 parents**

| Contender | Round trips | Statements | Mean ± SD | Allocated | vs Torpor |
|---|---:|---:|---:|---:|---:|
| Torpor | 2 | 2 | 250 µs ± 20 µs | 25.9 KB | 1.00x |
| NpgsqlLazy | 2 | 2 | 239 µs ± 20 µs | 8.8 KB | 0.95x |
| NpgsqlJoin | 1 | 1 | 270 µs ± 10 µs | 6.2 KB | 1.08x |
| NpgsqlBatch | 1 | 2 | 305 µs ± 15 µs | 8.3 KB | 1.22x |
| NpgsqlAny | 2 | 2 | 218 µs ± 8 µs | 9.5 KB | 0.87x |

**c: list M=10 children, K=10 parents**

| Contender | Round trips | Statements | Mean ± SD | Allocated | vs Torpor |
|---|---:|---:|---:|---:|---:|
| Torpor | 11 | 11 | 994 µs ± 102 µs | 33.0 KB | 1.00x |
| NpgsqlLazy | 11 | 11 | 929 µs ± 92 µs | 20.6 KB | 0.93x |
| NpgsqlJoin | 1 | 1 | 276 µs ± 14 µs | 7.9 KB | 0.28x |
| NpgsqlBatch | 1 | 2 | 326 µs ± 15 µs | 10.1 KB | 0.33x |
| NpgsqlAny | 2 | 2 | 255 µs ± 23 µs | 12.1 KB | 0.26x |

**c: list M=100 children, K=10 parents**

| Contender | Round trips | Statements | Mean ± SD | Allocated | vs Torpor |
|---|---:|---:|---:|---:|---:|
| Torpor | 11 | 11 | 1.42 ms ± 57 µs | 180.4 KB | 1.00x |
| NpgsqlLazy | 11 | 11 | 1.25 ms ± 50 µs | 62.3 KB | 0.88x |
| NpgsqlJoin | 1 | 1 | 457 µs ± 21 µs | 38.2 KB | 0.32x |
| NpgsqlBatch | 1 | 2 | 595 µs ± 21 µs | 52.0 KB | 0.42x |
| NpgsqlAny | 2 | 2 | 443 µs ± 37 µs | 53.9 KB | 0.31x |

**c: list M=100 children, K=100 parents**

| Contender | Round trips | Statements | Mean ± SD | Allocated | vs Torpor |
|---|---:|---:|---:|---:|---:|
| Torpor | 101 | 101 | 8.00 ms ± 1.01 ms | 250.5 KB | 1.00x |
| NpgsqlLazy | 101 | 101 | 9.89 ms ± 370 µs | 182.1 KB | 1.24x |
| NpgsqlJoin | 1 | 1 | 466 µs ± 18 µs | 57.4 KB | 0.06x |
| NpgsqlBatch | 1 | 2 | 636 µs ± 16 µs | 71.4 KB | 0.08x |
| NpgsqlAny | 2 | 2 | 533 µs ± 30 µs | 83.6 KB | 0.07x |


## What this says for the next stage

- Torpor's lazy path is as fast as the same statements written by hand; the work to win is the number
  of statements, then the allocation per loaded row.
- The hypothesis "second statement keyed by `ANY($1)`, no JOIN" holds on these numbers: `NpgsqlAny`
  is the fastest or within noise of the fastest in every multi-parent case, and a `JOIN` loses as soon
  as N is 100. The one-round-trip `DbBatch` is not better than two round trips on loopback, so the
  batch buys nothing here and costs a second parse of the parents' predicate; it should be justified
  by the network, not by these numbers.
- A single key must keep the scalar `= $1`.
- Round trips measured by `LoadingVerification` should become assertions of the step-3 tests.

## Gaps found in the tests while preparing this

See `~/HANDOVER.md` of the run and the commit message: the lazy loaders pass the new many-owner,
modified-owner, versioned, schema-qualified and tenant-scoped scenarios (10 tests); no bug found in them.
One bug found in the benchmark host itself: it could not start on `main` (EF Core refused the model once
`Order` had `Lines` and `Customer`); `OrderEntityConfiguration` now ignores both.

## After: batched lazy collections (step 3, slices 1 and 2; same sandbox, same command plus `*GetByIdBenchmarks*` `*LoadManyByIdBenchmarks*`)

Measured on 2026-12-08, one launch (`--launchCount 1 --warmupCount 5 --iterationCount 12`), the sample's
`Lines` mapped with `BatchSize(25)`. The `Torpor` contender is unchanged code: it now takes the batched
lazy path. **Only collections are batched.** Query-level fetch (`TorporFetch`) and reference batching are
not implemented, so case (c) runs the code it ran before and its differences from the "before" column are
run-to-run variance (up to about 30% in this single-launch setup), not an effect.

| Case | Before (mean, counted RT) | After (mean, counted RT) | After, allocated | Best hand-written (`NpgsqlAny`) |
|---|---|---|---|---|
| b. M=10, N=10 | counted 11 RT | 359 µs, 2 RT | 112 KB | 314 µs, 2 RT |
| b. M=10, N=100 | counted 11 RT | 821 µs, 2 RT | 739 KB | 684 µs, 2 RT |
| b. M=100, N=10 | 8.61 ms, 101 RT | 1.65 ms, 5 RT (1 + ⌈100/25⌉) | 748 KB | 0.93 ms, 2 RT |
| b. M=100, N=100 | 20.83 ms, 101 RT | 7.87 ms, 5 RT | 6,322 KB | 4.65 ms, 2 RT |
| a. `Get` + N=10 / N=100 | 258 / 302 µs, 2 RT | 188 / 266 µs, 2 RT (a lone owner keeps the scalar statement) | n/a | `NpgsqlBatch` 147 / 213 µs, 1 RT |
| c. M=100, K=10 / K=100 | 1.42 ms (K=10) / 8.00 ms (K=100) | 0.99 / 6.01 ms, 1 + K RT (unchanged code) | 180 / 251 KB | `NpgsqlJoin` 0.39 / 0.40 ms |

Round trips are the counts `LoadingVerification` writes to `loading-counts.md` (counted, not inferred):
b with M=100 is 5 for Torpor, 2 for the hand-written `ANY` form, 101 for the lazy control.
Torpor's batched path is still 1.8 to 1.7 times the hand-written `ANY` form at M=100 and its allocations
remain several times higher (the per-row allocation target of the ADR, not addressed). Case (a) is still
two round trips: only `Get` with a fetch (not built) would make it one.

**No-regression gate** (same flags, same sandbox): `GetByIdBenchmarks.Torpor` 117.3 µs ± 9.8 µs, 5.09 KB
(baseline 117 µs ± 9, 5.0 KB): unchanged. `LoadManyByIdBenchmarks.Torpor` Count=10: 944 µs ± 73 µs,
25.12 KB (baseline 1.04 ms ± 136 µs, 25.1 KB): unchanged within spread.

## After: query-level fetch of collections (ADR-0017 slice 3; same sandbox, same command)

Measured on 2026-12-08, one launch (`scripts/run-benchmarks.sh --filter '*ChildrenOfOneBenchmarks*'
'*ChildrenOfManyBenchmarks*' --launchCount 1 --warmupCount 5 --iterationCount 12`), decided before the
run and run once. New contender `TorporFetch`: (a) `GetAsync(id, OrderAssociations.Lines)`; (b) the same
criteria with `.Fetch(OrderAssociations.Lines)`. `Torpor` is unchanged code over the sample's
`BatchSize(25)`, i.e. the batched lazy path. All rows below come from this one run (the hand-written rows
moved by up to about 20% against the previous section: run-to-run variance of this single-launch setup).

| Case | `Torpor` batched lazy (mean, RT, alloc) | `TorporFetch` (mean, RT, alloc) | `NpgsqlAny` (mean, RT, alloc) |
|---|---|---|---|
| b. M=10, N=10 | 318 µs, 2 RT, 112 KB | 315 µs, 2 RT, 112 KB | 277 µs, 2 RT, 23 KB |
| b. M=10, N=100 | 764 µs, 2 RT, 739 KB | 745 µs, 2 RT, 739 KB | 697 µs, 2 RT, 149 KB |
| b. M=100, N=10 | 1.51 ms, 5 RT, 748 KB | 1.42 ms, 2 RT, 941 KB | 1.05 ms, 2 RT, 199 KB |
| b. M=100, N=100 | 9.14 ms ± 0.26, 5 RT, 6,322 KB | **9.55 ms ± 0.29, 2 RT, 8,859 KB** | 5.12 ms, 2 RT, 1,449 KB |
| a. N=10 | 189 µs, 2 RT, 16.5 KB | 189 µs, 2 RT, 17.9 KB | `NpgsqlBatch` 149 µs, 1 RT |
| a. N=100 | 247 µs, 2 RT, 86.0 KB | 243 µs, 2 RT, 87.3 KB | `NpgsqlBatch` 186 µs, 1 RT |

Round trips are counted by `LoadingVerification` (`loading-counts.md`), not inferred: `TorporFetch` is
2 in every (a) and (b) case; batched lazy `Torpor` is 2 for M=10 and 5 (1 + ⌈100/25⌉) for M=100.

What it says, plainly:
- **(b) M=100:** the fetch saves 3 round trips on loopback; with N=10 it is 6% faster than the batched lazy
  path, with N=100 it is **4% slower** (9.55 against 9.14 ms, the spreads touch) and in both it
  **allocates more** (941 against 748 KB; 8.9 against 6.3 MB). The extra allocation is not explained by
  this run; the candidates are the one 100-key grouping (`KeyBatch`, `GroupedEntityList`) and one staging
  set of 10,000 children published at once, against four sets of 2,500. Not measured further here.
- Torpor with or without fetch stays 1.4 to 1.9 times the hand-written `ANY` form at M=100 and allocates
  4 to 6 times more (the per-row allocation target, ADR-0017 Open question 11, untouched).
- **(a)** is unchanged: `Get` with a fetch still costs 2 round trips because the one-`DbBatch` miss was not
  built (ADR-0017 Amendment 2); its value is the asynchronous eager load, not speed.
- The `GetByIdBenchmarks`/`LoadManyByIdBenchmarks` no-regression gate was **not re-run** for this slice.
  Plain `Get` is unchanged code; a criteria without fetch gained one branch, and every staged query's
  `PublishStaged` is now validate-then-publish (the same checks in two loops). Unmeasured.

**Explained and reduced afterwards (note 0015, 2026-12-08).** The fetch's extra allocation was its staging set
(a list and a dictionary doubling to hold 10,000 children, 260 B a child more than batched lazy loading,
which reuses four small sets), and both paths paid the entry table's doubling at publication. After the fix
(same cases, `4b13012` against `ba79433`, allocated): b with M=100, N=10: 749 → 560 KB (lazy), 941 → 530 KB
(fetch); N=100: 6,323 → 3,986 KB (lazy), 8,858 → 3,742 KB (fetch); (a) N=100: 86.0 → 46.7 KB (lazy), 87.5 →
48.1 KB (fetch). A fetch now allocates less than batched lazy loading at 100 owners and the same at 10; the
hand-written `ANY` form is still 2.6 to 2.8 times lower. Time did not move beyond the spread.
