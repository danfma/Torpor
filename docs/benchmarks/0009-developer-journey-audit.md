# Benchmark 0009: what the developer-journey phases cost

An audit of Phases 1 to 5 and 7 of `plans/developer-journey-8020.md`, which merged without their
benchmark gate, and of the costs that notes 0005, 0006 and 0007 recorded as unmeasured. Base is
`f0588e9` (`main` before Phase 1); head is `origin/main` at `96a6ec4` plus the harness repair
`bafa85f` (benchmark code only, below). No production code was changed.

**Integration note (2026-12-08).** The numbers measure `96a6ec4` plus the harness repair. The note
was merged into `main` after `332d98b`...`aeac2fb` (multi-tenancy by column and by route,
schema-qualified tables, DTO projections, the tenancy finishing round, the database-generated
version, batched lazy collections, ADR-0017). Those changed `CollectionCascadePass`,
`EntityTracker` and `Session`, and none of that was re-measured. The "by reading" attributions in
finding 1 and recommendations 1 to 4 describe the code of `96a6ec4` (for example, `main` now tests
`PersistentBag { Modified: false }` in the membership check, close to recommendation 1's fast
path). Also, the seed of `main` (`SeedChildren`) gives orders 1-200 lines and orders 201-400 a
customer. The cascade-pass and lookahead benchmarks, which load up to 1000 seeded orders, now
hydrate non-null customer keys and measure different work from the rows below.

Measured on 2026-12-08. **Development notes, not a public claim.**

Finding 1 was re-measured on a later `main` and reduced there: see note 0013.
Finding 2 was re-measured by allocated bytes on a later `main`, with the cause of the allocation searched
phase by phase: see note 0014.

**Read this first.**

- **One confirmed CPU regression: the flush of a session with nothing to write.** Clean flush of
  one tracked `Order`, P50 median over three rounds: 24.02 ns on base, 85.78 ns on head (+61.8 ns,
  +257%). The cascade pass of Phase 3 is 29.87 ns of it, measured apart (mean, one entity); the
  rest (about 33 ns) is not isolated. With N tracked orders the whole clean flush costs about
  43 ns per order on head, 19 ns of it the cascade pass. Every auto-flush before a query pays it.
- **Two probable regressions, not isolated: the many-write flushes at 100 writes.**
  `InsertMany` at 100 rose in both comparison sets (+10.88%, +13.80% P50), more than EF Core
  sending the same SQL (+4.74%); `UpdateMany` at 100 rose in both (+32.53%, +8.93%) while EF Core
  fell (−6.66%). In-run, EF Core's ratio to Torpor at 100 updates fell from 1.37 to 1.53 on
  base to 1.10 to 1.30 on head (no overlap); at 100 inserts the ranges overlap (1.51 to 1.72
  against 1.39 to 1.52), so the insert case is the weaker of the two. Torpor allocates 48 KB more per
  100 inserts and 79 KB more per 100 updates, in every round; EF Core allocates 4 to 8 KB more
  in either scenario (its allocation varies between rounds). The implicit
  transaction does not explain the updates: measured alone it costs nothing at 100 writes.
- **Every round-trip-bound row is within noise.** Get by id, load-modify-flush, load-many-by-id,
  unchanged flush, unique result and native `UPDATE` moved by −5% to +25% between sides, but the
  unchanged Dapper.AOT control in the same runs moved by −17% to +40%, and the per-round ranges
  of the control's in-run ratio to Torpor overlap between the sides for every one of them. On this
  machine, with three rounds, such a row cannot show a change below roughly 15%.
- **The unmeasured costs, now measured (JIT, head):** the `PersistentBag` of a hydrated `Order`,
  14.4 ns and 64 B; the cascade pass, 29.9 ns for one order and about 19 ns per further order;
  the checked-write lookahead, about 19 ns per clean versioned entity when the flush's first
  write is an insert; the implicit transaction, +51 µs at 10 updates (+13%) and no cost found
  at 100; the tenant ownership scan (`feat/multi-tenancy`), about 2.4 ns per tenant-owned entry,
  4.4 ns flat when the session holds only global entities.
- **Not done:** Native AOT (skipped on budget; JIT showed one CPU regression worth confirming
  there); the 0005 gate on an entity with no collection and the 0006 gate on an unversioned
  entity (the suite maps only the sample's `Order`, which is versioned and owns lines); a profile
  of the two probable regressions.

## Machine and method

| Item | Value |
|---|---|
| Machine | Cloud sandbox, Linux arm64, Neoverse-V2, 8 vCPU, 15 GiB, Debian 13 (Docker Hardened Images) |
| PostgreSQL | `postgres:17-alpine` (17.12) in Docker 29.10.1, limited to 2 CPUs and 2 GiB, a fresh container per run |
| .NET | SDK 11.0.100, runtime 10.0.15, Arm64 RyuJIT; BenchmarkDotNet 0.15.8, `MemoryDiagnoser` |
| Job | default job, `--launchCount 3 --maxIterationCount 20` |

`scripts/run-benchmarks-cloud.sh --compare` needs `sbx`, which this sandbox lacks, so its
in-sandbox part was reproduced: two worktrees (`f0588e9` and head), each run being a full
`scripts/run-benchmarks.sh` with its own PostgreSQL container and the same arguments, rounds
alternating which side goes first (base, head; head, base; base, head), and
`scripts/compare-benchmarks.sh` for the P50 summaries. Two comparison sets ran this way, three
rounds each: the main set (every scenario, Torpor plus Dapper.AOT for get by id and
load-modify-flush) and a control set (the remaining end-to-end scenarios, each with an unchanged
contender beside Torpor). The new benchmarks ran once on head (three launches each), since base
has no such code. The benchmark process was not pinned to cores.

`--maxIterationCount 20` caps BenchmarkDotNet's default of up to 100 iterations per launch: with
the default, the end-to-end rows would have taken about 15 hours per comparison set. A first
attempt with the default was stopped after four minutes, before any row finished; its log was
discarded.

The numbers to compare across sides are the P50 medians and, for end-to-end rows, the in-run ratio
to the unchanged contender. Absolute end-to-end times drift by up to 30% between runs of the same
commit (`GetByIdBenchmarks.Torpor` base: 128.6, 106.0 and 98.02 µs).

## What is comparable

The sample `Order` changed between the commits (a nullable `customer_id` reference, the `Lines`
collection with cascade, the version column mapped as `Version`), so neither side measures quite
the same work. The harness repair `bafa85f` changed only what head's API and schema forced:

| Benchmark | Same work on both sides? | Difference |
|---|---|---|
| Identity-map hit | Yes | — |
| Clean flush | No | Head's `Order` owns a collection, so the flush runs the cascade pass; measured apart below. |
| Hydration (in memory) | No | Head hydrates nine columns (the null customer key) and its `Order` object is larger: hand-written code allocates 184 B instead of 104 B on head, too. Compare Torpor against hand-written in the same run, minding that Torpor also reads the ninth column there and hand-written code does not. |
| Hydration (Npgsql row) | No | Torpor's generated code reads the ninth column on head; the hand-written rows still read eight. The staged row also wires the bag. |
| Get by id, load many, unchanged flush | No | Head hydrates the customer key and wires the bag and the loaders per order. |
| Load-modify-flush | No | Head's `UPDATE` sets and checks the version (two more parameters, `StaleObjectStateException` on 0 rows). |
| Update many | No | As load-modify-flush, and several versioned writes run in the implicit transaction instead of one atomic batch (ADR-0010). |
| Insert many | No | Head inserts nine columns and wraps each new order's list in a bag. |
| Unique result, native `UPDATE` | Yes in Torpor's code | The table has one more column and two foreign keys. |
| Dapper.AOT, EF Core compiled | Yes | Same SQL; EF Core's model ignores the new members (`bafa85f`). |

The repair itself: `TRUNCATE orders CASCADE` in the seed (head's `order_lines` references
`orders`), `Ignore` of `Customer`, `CustomerId` and `Lines` in the EF Core baseline model (its
convention discovery rejected `OrderLine`), the ninth column in both hydration fixtures, and the
collection select in the hand-built tracker of `NpgsqlRowBenchmarks`. Base ran its own harness.

## Results: P50 per round, main set

| P50 | Unit | base r1 | base r2 | base r3 | head r1 | head r2 | head r3 | base median | head median | head vs base |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| ExecuteUpdateBenchmarks.Torpor | μs | 215.5 | 225.9 | 216.2 | 231 | 230 | 233.9 | 216.2 | 231 | +6.85% |
| GetByIdBenchmarks.Torpor | μs | 128.6 | 106 | 98.02 | 115.6 | 114.1 | 113.8 | 106 | 114.1 | +7.64% |
| GetByIdBenchmarks.DapperAot | μs | 139.7 | 116.1 | 99.71 | 130.9 | 116.5 | 127.2 | 116.1 | 127.2 | +9.56% |
| InsertManyBenchmarks.Torpor, Count=10 | μs | 568.6 | 586.3 | 526 | 710.1 | 620.7 | 579 | 568.6 | 620.7 | +9.16% |
| InsertManyBenchmarks.Torpor, Count=100 | ms | 2.122 | 2.131 | 2.097 | 2.491 | 2.327 | 2.353 | 2.122 | 2.353 | +10.88% |
| LoadManyByIdBenchmarks.Torpor, Count=10 | μs | 883.7 | 855.3 | 860.2 | 1075 | 1046 | 1168 | 860.2 | 1075 | +24.97% |
| LoadModifyFlushBenchmarks.Torpor | μs | 227.6 | 217.6 | 207.8 | 236.6 | 269 | 275.3 | 217.6 | 269 | +23.62% |
| LoadModifyFlushBenchmarks.DapperAot | μs | 217.9 | 233.4 | 207.6 | 264.8 | 263.8 | 245.6 | 217.9 | 263.8 | +21.06% |
| UnchangedFlushBenchmarks.Torpor | μs | 101.2 | 119.7 | 109 | 122.9 | 123.4 | 132.9 | 109 | 123.4 | +13.21% |
| UniqueResultBenchmarks.Torpor | μs | 97.48 | 109.6 | 80.96 | 92.37 | 107.9 | 118.9 | 97.48 | 107.9 | +10.69% |
| UpdateManyBenchmarks.Torpor, Count=10 | ms | 1.486 | 1.442 | 1.209 | 1.42 | 1.515 | 1.883 | 1.442 | 1.515 | +5.06% |
| UpdateManyBenchmarks.Torpor, Count=100 | ms | 11.31 | 12.24 | 11.01 | 14.68 | 15.13 | 15 | 11.31 | 15 | +32.53% |
| HydrationBenchmarks.Torpor | ns | 42.37 | 44.39 | 42.14 | 53.82 | 54.75 | 58.54 | 42.37 | 54.75 | +29.22% |
| HydrationBenchmarks.TorporThroughTracker | ns | 47.17 | 46.82 | 45.04 | 58.48 | 58.99 | 62.76 | 46.82 | 58.99 | +25.99% |
| HydrationBenchmarks.HandWrittenDbDataReader | ns | 36.52 | 37.47 | 37.09 | 46.26 | 47.71 | 49.04 | 37.09 | 47.71 | +28.63% |
| NpgsqlRowBenchmarks.Torpor | ns | 348.1 | 351.8 | 347.5 | 376.3 | 372.2 | 378.9 | 348.1 | 376.3 | +8.10% |
| NpgsqlRowBenchmarks.TorporColumnMap | ns | 349 | 354.6 | 351.7 | 374.8 | 373.8 | 379.5 | 351.7 | 374.8 | +6.57% |
| NpgsqlRowBenchmarks.TorporThroughTracker | ns | 351.7 | 353.3 | 351.8 | 371.5 | 375.9 | 377.3 | 351.8 | 375.9 | +6.85% |
| NpgsqlRowBenchmarks.TorporMaterialize | ns | 377.4 | 372.3 | 381 | 400 | 400.3 | 406.4 | 377.4 | 400.3 | +6.07% |
| NpgsqlRowBenchmarks.TorporMaterializeWithoutProbe | ns | 356.2 | 354 | 353.6 | 379.1 | 378.3 | 377.1 | 354 | 378.3 | +6.86% |
| NpgsqlRowBenchmarks.TorporMaterializeStaged | ns | 497.6 | 495.1 | 497.9 | 566.3 | 557.9 | 555.7 | 497.6 | 557.9 | +12.12% |
| NpgsqlRowBenchmarks.HandWrittenDbDataReader | ns | 353.7 | 350.7 | 353 | 360.1 | 359.6 | 361.2 | 353 | 360.1 | +2.01% |
| CleanFlushBenchmarks.TorporFlush | ns | 24.02 | 24.05 | 23.12 | 86.98 | 85.73 | 85.78 | 24.02 | 85.78 | +257.12% |
| IdentityMapHitBenchmarks.TorporGet | ns | 30.2 | 29.83 | 31.45 | 30.3 | 29.64 | 30.33 | 30.2 | 30.3 | +0.33% |
| IdentityMapHitBenchmarks.TorporGetAsync | ns | 33.68 | 41.18 | 34.21 | 36.35 | 37.28 | 36.62 | 34.21 | 36.62 | +7.04% |

## Results: P50 per round, control set

| P50 | Unit | base r1 | base r2 | base r3 | head r1 | head r2 | head r3 | base median | head median | head vs base |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| ExecuteUpdateBenchmarks.Torpor | μs | 227.8 | 238.1 | 232 | 227.3 | 154 | 230.2 | 232 | 227.3 | -2.03% |
| ExecuteUpdateBenchmarks.DapperAot | μs | 169.7 | 116.9 | 121.3 | 175.4 | 169.8 | 153.3 | 121.3 | 169.8 | +39.98% |
| InsertManyBenchmarks.Torpor, Count=10 | μs | 602.2 | 486.1 | 493.5 | 610.8 | 548.4 | 633.5 | 493.5 | 610.8 | +23.77% |
| InsertManyBenchmarks.TorporPerCommand, Count=10 | ms | 1.071 | 1.066 | 1.015 | 1.341 | 1.009 | 1.298 | 1.066 | 1.298 | +21.82% |
| InsertManyBenchmarks.EfCoreCompiled, Count=10 | ms | 1.826 | 1.817 | 1.57 | 1.739 | 1.539 | 1.702 | 1.817 | 1.702 | -6.32% |
| InsertManyBenchmarks.Torpor, Count=100 | ms | 2.118 | 2.116 | 2.098 | 2.408 | 2.242 | 2.425 | 2.116 | 2.408 | +13.80% |
| InsertManyBenchmarks.TorporPerCommand, Count=100 | ms | 6.716 | 6.533 | 8.978 | 6.909 | 6.72 | 7.949 | 6.716 | 6.909 | +2.87% |
| InsertManyBenchmarks.EfCoreCompiled, Count=100 | ms | 3.225 | 3.184 | 3.578 | 3.361 | 3.378 | 3.55 | 3.225 | 3.378 | +4.74% |
| LoadManyByIdBenchmarks.Torpor, Count=10 | μs | 867.5 | 869.4 | 1077 | 959.5 | 881.1 | 893.6 | 869.4 | 893.6 | +2.78% |
| LoadManyByIdBenchmarks.DapperAot, Count=10 | ms | 0.8701 | 1.135 | 1.054 | 0.933 | 0.8792 | 0.8673 | 1.054 | 0.8792 | -16.58% |
| UnchangedFlushBenchmarks.Torpor | μs | 99.12 | 129 | 99.85 | 106.4 | 101.8 | 99.79 | 99.85 | 101.8 | +1.95% |
| UnchangedFlushBenchmarks.DapperAot | μs | 102.6 | 134.6 | 118.5 | 107.3 | 103.6 | 124.2 | 118.5 | 107.3 | -9.45% |
| UniqueResultBenchmarks.Torpor | μs | 81.06 | 112.1 | 108.4 | 103 | 90.32 | 107 | 108.4 | 103 | -4.96% |
| UniqueResultBenchmarks.DapperAot | μs | 82.92 | 112.4 | 112.8 | 94.99 | 83.9 | 110.1 | 112.4 | 94.99 | -15.49% |
| UpdateManyBenchmarks.Torpor, Count=10 | ms | 1.206 | 1.586 | 1.441 | 1.393 | 1.351 | 1.354 | 1.441 | 1.354 | -6.04% |
| UpdateManyBenchmarks.TorporPerCommand, Count=10 | ms | 1.659 | 2.09 | 2.345 | 1.821 | 1.754 | 1.736 | 2.09 | 1.754 | -16.08% |
| UpdateManyBenchmarks.EfCoreCompiled, Count=10 | ms | 1.703 | 1.742 | 2.215 | 1.764 | 1.952 | 1.778 | 1.742 | 1.778 | +2.07% |
| UpdateManyBenchmarks.Torpor, Count=100 | ms | 11.08 | 11.19 | 11.2 | 11.95 | 13.99 | 12.19 | 11.19 | 12.19 | +8.93% |
| UpdateManyBenchmarks.TorporPerCommand, Count=100 | ms | 15.83 | 16.01 | 17.69 | 16.25 | 20.68 | 16.12 | 16.01 | 16.25 | +1.49% |
| UpdateManyBenchmarks.EfCoreCompiled, Count=100 | ms | 14.96 | 17.14 | 16.31 | 15.29 | 15.14 | 15.22 | 16.31 | 15.22 | -6.66% |

## Results: mean, error, ratio and allocation per round

The ratio is against the class's baseline row in the same run (Torpor, or `TorporFlush`,
`TorporGet` and the first Torpor row of the hydration classes).

Main set:

| Row | Side | r1 Mean ± Error | r2 | r3 | Ratio r1, r2, r3 | Allocated |
|---|---|---:|---:|---:|---:|---:|
| CleanFlushBenchmarks.TorporFlush | base | 23.95 ns ± 0.373 ns | 24.50 ns ± 0.746 ns | 23.30 ns ± 0.183 ns | 1.00, 1.00, 1.00 | - |
| CleanFlushBenchmarks.TorporFlush | head | 87.53 ns ± 1.257 ns | 85.54 ns ± 0.492 ns | 85.27 ns ± 0.508 ns | 1.00, 1.00, 1.00 | - |
| ExecuteUpdateBenchmarks.Torpor | base | 192.5 μs ± 23.04 μs | 228.8 μs ± 6.29 μs | 183.4 μs ± 28.04 μs | 1.08, 1.00, 1.13 | 2.99 KB |
| ExecuteUpdateBenchmarks.Torpor | head | 231.6 μs ± 4.94 μs | 225.5 μs ± 12.61 μs | 232.1 μs ± 5.68 μs | 1.00, 1.02, 1.00 | 3.09 KB |
| GetByIdBenchmarks.DapperAot | base | 140.0 μs ± 2.58 μs | 115.4 μs ± 3.20 μs | 100.57 μs ± 1.257 μs | 1.10, 1.08, 1.03 | 3.8 KB |
| GetByIdBenchmarks.DapperAot | head | 130.5 μs ± 4.49 μs | 115.9 μs ± 4.37 μs | 125.3 μs ± 5.93 μs | 1.12, 1.02, 1.10 | 3.88 KB |
| GetByIdBenchmarks.Torpor | base | 127.8 μs ± 5.12 μs | 107.8 μs ± 4.43 μs | 98.13 μs ± 1.252 μs | 1.01, 1.01, 1.00 | 4.05 KB |
| GetByIdBenchmarks.Torpor | head | 117.9 μs ± 5.18 μs | 114.6 μs ± 3.18 μs | 115.9 μs ± 6.73 μs | 1.01, 1.00, 1.01 | 5.01 KB |
| HydrationBenchmarks.HandWrittenDbDataReader | base | 37.08 ns ± 0.494 ns | 37.42 ns ± 0.174 ns | 37.05 ns ± 0.200 ns | 0.87, 0.85, 0.87 | 104 B |
| HydrationBenchmarks.HandWrittenDbDataReader | head | 46.68 ns ± 0.371 ns | 47.59 ns ± 0.463 ns | 49.34 ns ± 0.522 ns | 0.86, 0.87, 0.84 | 184 B |
| HydrationBenchmarks.Torpor | base | 42.67 ns ± 0.289 ns | 44.29 ns ± 0.530 ns | 42.38 ns ± 0.240 ns | 1.00, 1.00, 1.00 | 104 B |
| HydrationBenchmarks.Torpor | head | 54.02 ns ± 0.613 ns | 54.70 ns ± 0.192 ns | 58.50 ns ± 0.546 ns | 1.00, 1.00, 1.00 | 184 B |
| HydrationBenchmarks.TorporThroughTracker | base | 46.60 ns ± 0.589 ns | 47.15 ns ± 0.518 ns | 45.77 ns ± 0.586 ns | 1.09, 1.07, 1.08 | 104 B |
| HydrationBenchmarks.TorporThroughTracker | head | 58.87 ns ± 0.833 ns | 58.81 ns ± 0.342 ns | 63.75 ns ± 1.363 ns | 1.09, 1.08, 1.09 | 184 B |
| IdentityMapHitBenchmarks.TorporGet | base | 30.10 ns ± 0.084 ns | 29.76 ns ± 0.229 ns | 32.23 ns ± 0.864 ns | 1.00, 1.00, 1.00 | - |
| IdentityMapHitBenchmarks.TorporGet | head | 31.34 ns ± 0.845 ns | 30.26 ns ± 0.505 ns | 33.63 ns ± 2.765 ns | 1.00, 1.00, 1.02 | - |
| IdentityMapHitBenchmarks.TorporGetAsync | base | 34.17 ns ± 0.433 ns | 40.78 ns ± 2.281 ns | 34.03 ns ± 0.309 ns | 1.14, 1.37, 1.06 | - |
| IdentityMapHitBenchmarks.TorporGetAsync | head | 36.36 ns ± 0.187 ns | 37.08 ns ± 0.255 ns | 38.79 ns ± 2.020 ns | 1.16, 1.23, 1.17 | - |
| InsertManyBenchmarks.Torpor, 10 | base | 589.5 μs ± 34.45 μs | 580.9 μs ± 23.67 μs | 502.4 μs ± 27.04 μs | 1.02, 1.01, 1.02 | 28.05 KB |
| InsertManyBenchmarks.Torpor, 10 | head | 703.3 μs ± 52.34 μs | 623.1 μs ± 37.02 μs | 564.2 μs ± 31.03 μs | 1.03, 1.02, 1.02 | 33.86 KB |
| InsertManyBenchmarks.Torpor, 100 | base | 2,221.2 μs ± 110.97 μs | 2,161.3 μs ± 52.72 μs | 2,112.0 μs ± 25.94 μs | 1.01, 1.00, 1.00 | 247.91 KB |
| InsertManyBenchmarks.Torpor, 100 | head | 2,502.4 μs ± 45.07 μs | 2,318.6 μs ± 28.10 μs | 2,364.7 μs ± 32.88 μs | 1.00, 1.00, 1.00 | 296.15 KB |
| LoadManyByIdBenchmarks.Torpor, 10 | base | 918.1 μs ± 35.60 μs | 856.6 μs ± 7.41 μs | 861.0 μs ± 3.60 μs | 1.01, 1.00, 1.00 | 21.35 KB |
| LoadManyByIdBenchmarks.Torpor, 10 | head | 1.069 ms ± 0.0559 ms | 1.052 ms ± 0.0454 ms | 1.141 ms ± 0.0587 ms | 1.01, 1.01, 1.01 | 25.05 KB |
| LoadModifyFlushBenchmarks.DapperAot | base | 230.0 μs ± 11.36 μs | 238.0 μs ± 14.65 μs | 209.2 μs ± 2.44 μs | 1.00, 1.09, 1.01 | 5.25 KB |
| LoadModifyFlushBenchmarks.DapperAot | head | 263.9 μs ± 8.23 μs | 263.4 μs ± 11.87 μs | 247.3 μs ± 7.68 μs | 1.11, 0.98, 0.91 | 5.33 KB |
| LoadModifyFlushBenchmarks.Torpor | base | 232.4 μs ± 9.08 μs | 218.7 μs ± 8.14 μs | 208.0 μs ± 1.22 μs | 1.01, 1.01, 1.00 | 5.55 KB |
| LoadModifyFlushBenchmarks.Torpor | head | 239.0 μs ± 8.39 μs | 269.8 μs ± 7.93 μs | 277.5 μs ± 18.11 μs | 1.01, 1.00, 1.02 | 7.06 KB |
| NpgsqlRowBenchmarks.HandWrittenDbDataReader | base | 352.6 ns ± 1.77 ns | 350.6 ns ± 1.70 ns | 355.2 ns ± 2.43 ns | 1.01, 0.99, 1.02 | 272 B |
| NpgsqlRowBenchmarks.HandWrittenDbDataReader | head | 361.3 ns ± 1.29 ns | 359.7 ns ± 0.50 ns | 361.4 ns ± 0.67 ns | 0.96, 0.96, 0.94 | 352 B |
| NpgsqlRowBenchmarks.Torpor | base | 348.9 ns ± 0.99 ns | 354.1 ns ± 2.02 ns | 347.8 ns ± 0.55 ns | 1.00, 1.00, 1.00 | 272 B |
| NpgsqlRowBenchmarks.Torpor | head | 376.3 ns ± 0.24 ns | 373.5 ns ± 1.57 ns | 382.8 ns ± 3.41 ns | 1.00, 1.00, 1.00 | 352 B |
| NpgsqlRowBenchmarks.TorporColumnMap | base | 349.6 ns ± 1.08 ns | 363.2 ns ± 5.87 ns | 350.3 ns ± 1.24 ns | 1.00, 1.03, 1.01 | 272 B |
| NpgsqlRowBenchmarks.TorporColumnMap | head | 375.8 ns ± 1.38 ns | 374.1 ns ± 0.54 ns | 379.5 ns ± 2.18 ns | 1.00, 1.00, 0.99 | 352 B |
| NpgsqlRowBenchmarks.TorporMaterialize | base | 377.4 ns ± 3.63 ns | 374.6 ns ± 2.36 ns | 377.7 ns ± 2.79 ns | 1.08, 1.06, 1.09 | 272 B |
| NpgsqlRowBenchmarks.TorporMaterialize | head | 399.3 ns ± 1.43 ns | 400.5 ns ± 1.61 ns | 408.5 ns ± 3.11 ns | 1.06, 1.07, 1.07 | 352 B |
| NpgsqlRowBenchmarks.TorporMaterializeStaged | base | 499.1 ns ± 1.36 ns | 496.0 ns ± 1.82 ns | 498.2 ns ± 0.63 ns | 1.43, 1.40, 1.43 | 272 B |
| NpgsqlRowBenchmarks.TorporMaterializeStaged | head | 568.7 ns ± 6.71 ns | 556.7 ns ± 2.27 ns | 556.9 ns ± 1.45 ns | 1.51, 1.49, 1.46 | 416 B |
| NpgsqlRowBenchmarks.TorporMaterializeWithoutProbe | base | 356.0 ns ± 1.98 ns | 354.5 ns ± 0.60 ns | 355.1 ns ± 1.28 ns | 1.02, 1.00, 1.02 | 272 B |
| NpgsqlRowBenchmarks.TorporMaterializeWithoutProbe | head | 382.5 ns ± 3.67 ns | 378.7 ns ± 0.88 ns | 377.8 ns ± 1.14 ns | 1.02, 1.01, 0.99 | 352 B |
| NpgsqlRowBenchmarks.TorporThroughTracker | base | 351.3 ns ± 0.59 ns | 353.7 ns ± 0.65 ns | 351.7 ns ± 0.41 ns | 1.01, 1.00, 1.01 | 272 B |
| NpgsqlRowBenchmarks.TorporThroughTracker | head | 371.8 ns ± 0.61 ns | 375.5 ns ± 0.56 ns | 380.7 ns ± 3.76 ns | 0.99, 1.01, 0.99 | 352 B |
| UnchangedFlushBenchmarks.Torpor | base | 105.9 μs ± 4.11 μs | 118.1 μs ± 5.10 μs | 110.5 μs ± 4.76 μs | 1.00, 1.01, 1.01 | 4.06 KB |
| UnchangedFlushBenchmarks.Torpor | head | 119.7 μs ± 6.31 μs | 123.0 μs ± 4.99 μs | 133.1 μs ± 4.52 μs | 1.01, 1.01, 1.01 | 5.17 KB |
| UniqueResultBenchmarks.Torpor | base | 97.48 μs ± 4.379 μs | 105.7 μs ± 6.41 μs | 81.57 μs ± 1.559 μs | 1.01, 1.02, 1.00 | 2.82 KB |
| UniqueResultBenchmarks.Torpor | head | 93.33 μs ± 3.791 μs | 108.3 μs ± 3.97 μs | 118.5 μs ± 3.74 μs | 1.01, 1.01, 1.00 | 2.92 KB |
| UpdateManyBenchmarks.Torpor, 10 | base | 1.474 ms ± 0.0939 ms | 1.465 ms ± 0.0668 ms | 1.208 ms ± 0.0079 ms | 1.02, 1.01, 1.00 | 29.44 KB |
| UpdateManyBenchmarks.Torpor, 10 | head | 1.485 ms ± 0.0667 ms | 1.550 ms ± 0.0670 ms | 1.894 ms ± 0.0539 ms | 1.01, 1.01, 1.00 | 38.86 KB |
| UpdateManyBenchmarks.Torpor, 100 | base | 11.342 ms ± 0.0998 ms | 12.530 ms ± 0.5598 ms | 11.019 ms ± 0.0760 ms | 1.00, 1.01, 1.00 | 262.9 KB |
| UpdateManyBenchmarks.Torpor, 100 | head | 14.317 ms ± 0.7702 ms | 14.809 ms ± 0.5179 ms | 14.420 ms ± 0.6326 ms | 1.01, 1.01, 1.01 | 342.28 KB |

Control set:

| Row | Side | r1 Mean ± Error | r2 | r3 | Ratio r1, r2, r3 | Allocated |
|---|---|---:|---:|---:|---:|---:|
| ExecuteUpdateBenchmarks.DapperAot | base | 160.3 μs ± 12.06 μs | 164.5 μs ± 29.95 μs | 154.5 μs ± 23.50 μs | 0.77, 0.71, 0.71 | 2.86 KB |
| ExecuteUpdateBenchmarks.DapperAot | head | 171.8 μs ± 19.28 μs | 180.6 μs ± 9.46 μs | 175.5 μs ± 20.11 μs | 0.76, 1.12, 0.83 | 2.86 KB |
| ExecuteUpdateBenchmarks.Torpor | base | 216.8 μs ± 17.01 μs | 231.6 μs ± 5.87 μs | 224.8 μs ± 12.68 μs | 1.05, 1.00, 1.03 | 2.99 KB |
| ExecuteUpdateBenchmarks.Torpor | head | 228.1 μs ± 6.68 μs | 175.3 μs ± 23.73 μs | 219.9 μs ± 17.29 μs | 1.00, 1.09, 1.04 | 3.09 KB |
| InsertManyBenchmarks.EfCoreCompiled, 10 | base | 1,659.6 μs ± 155.42 μs | 1,658.0 μs ± 180.68 μs | 1,532.8 μs ± 138.53 μs | 2.78, 3.25, 3.02 | 142.1 KB |
| InsertManyBenchmarks.EfCoreCompiled, 10 | head | 1,738.9 μs ± 212.58 μs | 1,469.7 μs ± 177.22 μs | 1,611.2 μs ± 219.15 μs | 2.91, 2.66, 2.57 | 142.87 KB |
| InsertManyBenchmarks.EfCoreCompiled, 100 | base | 3,288.8 μs ± 72.06 μs | 3,191.8 μs ± 31.21 μs | 3,620.4 μs ± 105.04 μs | 1.55, 1.51, 1.72 | 1344.06 KB |
| InsertManyBenchmarks.EfCoreCompiled, 100 | head | 3,362.5 μs ± 28.65 μs | 3,389.4 μs ± 26.50 μs | 3,661.4 μs ± 129.16 μs | 1.39, 1.52, 1.51 | 1348.04 KB |
| InsertManyBenchmarks.Torpor, 10 | base | 599.9 μs ± 21.52 μs | 516.9 μs ± 27.02 μs | 510.5 μs ± 17.62 μs | 1.01, 1.01, 1.01 | 28.05 KB |
| InsertManyBenchmarks.Torpor, 10 | head | 601.9 μs ± 23.67 μs | 556.8 μs ± 20.93 μs | 635.2 μs ± 30.85 μs | 1.01, 1.01, 1.01 | 33.87 KB |
| InsertManyBenchmarks.Torpor, 100 | base | 2,124.3 μs ± 19.85 μs | 2,117.2 μs ± 13.46 μs | 2,102.2 μs ± 25.93 μs | 1.00, 1.00, 1.00 | 247.92 KB |
| InsertManyBenchmarks.Torpor, 100 | head | 2,417.7 μs ± 22.78 μs | 2,234.0 μs ± 15.88 μs | 2,430.6 μs ± 51.88 μs | 1.00, 1.00, 1.00 | 296.16 KB |
| InsertManyBenchmarks.TorporPerCommand, 10 | base | 1,058.9 μs ± 45.14 μs | 1,052.2 μs ± 32.39 μs | 996.9 μs ± 38.70 μs | 1.78, 2.06, 1.96 | 33.5 KB |
| InsertManyBenchmarks.TorporPerCommand, 10 | head | 1,340.7 μs ± 85.80 μs | 1,052.9 μs ± 46.77 μs | 1,312.2 μs ± 72.82 μs | 2.25, 1.90, 2.09 | 36.08 KB |
| InsertManyBenchmarks.TorporPerCommand, 100 | base | 6,757.1 μs ± 118.69 μs | 6,539.0 μs ± 62.31 μs | 8,923.9 μs ± 483.82 μs | 3.18, 3.09, 4.25 | 269.73 KB |
| InsertManyBenchmarks.TorporPerCommand, 100 | head | 7,458.8 μs ± 589.41 μs | 6,724.9 μs ± 70.50 μs | 8,161.9 μs ± 400.09 μs | 3.09, 3.01, 3.36 | 318.14 KB |
| LoadManyByIdBenchmarks.DapperAot, 10 | base | 869.1 μs ± 4.74 μs | 1,140.3 μs ± 35.52 μs | 1.050 ms ± 0.0532 ms | 1.00, 1.20, 0.98 | 25.21 KB |
| LoadManyByIdBenchmarks.DapperAot, 10 | head | 967.2 μs ± 38.77 μs | 877.7 μs ± 4.89 μs | 867.6 μs ± 7.02 μs | 1.01, 0.99, 0.97 | 25.99 KB |
| LoadManyByIdBenchmarks.Torpor, 10 | base | 869.3 μs ± 8.28 μs | 963.9 μs ± 70.04 μs | 1.078 ms ± 0.0346 ms | 1.00, 1.02, 1.00 | 21.35 KB |
| LoadManyByIdBenchmarks.Torpor, 10 | head | 957.1 μs ± 31.44 μs | 882.6 μs ± 9.40 μs | 895.1 μs ± 8.93 μs | 1.00, 1.00, 1.00 | 25.05 KB |
| UnchangedFlushBenchmarks.DapperAot | base | 102.30 μs ± 0.585 μs | 133.5 μs ± 3.37 μs | 120.2 μs ± 5.71 μs | 1.03, 1.04, 1.17 | 3.83 KB |
| UnchangedFlushBenchmarks.DapperAot | head | 107.2 μs ± 1.52 μs | 103.8 μs ± 0.70 μs | 123.5 μs ± 4.23 μs | 1.00, 0.98, 1.20 | 3.91 KB |
| UnchangedFlushBenchmarks.Torpor | base | 99.12 μs ± 0.352 μs | 128.9 μs ± 2.42 μs | 103.0 μs ± 3.39 μs | 1.00, 1.00, 1.00 | 4.08 KB |
| UnchangedFlushBenchmarks.Torpor | head | 107.8 μs ± 1.94 μs | 106.9 μs ± 3.94 μs | 103.2 μs ± 3.31 μs | 1.00, 1.00, 1.00 | 5.19 KB |
| UniqueResultBenchmarks.DapperAot | base | 83.08 μs ± 0.601 μs | 111.9 μs ± 3.91 μs | 111.9 μs ± 3.57 μs | 1.03, 1.06, 1.02 | 2.79 KB |
| UniqueResultBenchmarks.DapperAot | head | 95.18 μs ± 3.118 μs | 86.99 μs ± 2.899 μs | 109.2 μs ± 4.37 μs | 0.96, 0.96, 1.04 | 2.79 KB |
| UniqueResultBenchmarks.Torpor | base | 81.04 μs ± 0.237 μs | 107.6 μs ± 5.86 μs | 109.9 μs ± 3.12 μs | 1.00, 1.02, 1.00 | 2.82 KB |
| UniqueResultBenchmarks.Torpor | head | 100.97 μs ± 5.236 μs | 91.35 μs ± 4.652 μs | 106.0 μs ± 3.66 μs | 1.01, 1.01, 1.01 | 2.92 KB |
| UpdateManyBenchmarks.EfCoreCompiled, 10 | base | 1.702 ms ± 0.0089 ms | 1.742 ms ± 0.0129 ms | 2.200 ms ± 0.0584 ms | 1.41, 1.12, 1.51 | 129.78 KB |
| UpdateManyBenchmarks.EfCoreCompiled, 10 | head | 1.762 ms ± 0.0174 ms | 1.936 ms ± 0.0856 ms | 1.804 ms ± 0.0398 ms | 1.27, 1.43, 1.33 | 130.39 KB |
| UpdateManyBenchmarks.EfCoreCompiled, 100 | base | 15.195 ms ± 0.2734 ms | 17.195 ms ± 0.4944 ms | 16.532 ms ± 0.4396 ms | 1.37, 1.53, 1.48 | 1246.08 KB |
| UpdateManyBenchmarks.EfCoreCompiled, 100 | head | 15.591 ms ± 0.3336 ms | 15.477 ms ± 0.4262 ms | 15.220 ms ± 0.1260 ms | 1.30, 1.10, 1.24 | 1253.8 KB |
| UpdateManyBenchmarks.Torpor, 10 | base | 1.208 ms ± 0.0053 ms | 1.557 ms ± 0.0490 ms | 1.469 ms ± 0.0604 ms | 1.00, 1.00, 1.01 | 29.43 KB |
| UpdateManyBenchmarks.Torpor, 10 | head | 1.392 ms ± 0.0062 ms | 1.352 ms ± 0.0079 ms | 1.356 ms ± 0.0035 ms | 1.00, 1.00, 1.00 | 38.86 KB |
| UpdateManyBenchmarks.Torpor, 100 | base | 11.128 ms ± 0.0836 ms | 11.229 ms ± 0.0952 ms | 11.211 ms ± 0.1146 ms | 1.00, 1.00, 1.00 | 262.9 KB |
| UpdateManyBenchmarks.Torpor, 100 | head | 11.976 ms ± 0.0965 ms | 14.050 ms ± 0.3543 ms | 12.234 ms ± 0.1094 ms | 1.00, 1.00, 1.00 | 342.28 KB |
| UpdateManyBenchmarks.TorporPerCommand, 10 | base | 1.662 ms ± 0.0073 ms | 2.090 ms ± 0.0911 ms | 2.355 ms ± 0.0696 ms | 1.38, 1.35, 1.62 | 32.33 KB |
| UpdateManyBenchmarks.TorporPerCommand, 10 | head | 1.827 ms ± 0.0195 ms | 1.791 ms ± 0.0482 ms | 1.738 ms ± 0.0090 ms | 1.31, 1.32, 1.28 | 40.15 KB |
| UpdateManyBenchmarks.TorporPerCommand, 100 | base | 15.905 ms ± 0.2035 ms | 16.190 ms ± 0.3719 ms | 17.905 ms ± 0.7968 ms | 1.43, 1.44, 1.60 | 294.29 KB |
| UpdateManyBenchmarks.TorporPerCommand, 100 | head | 16.486 ms ± 0.2743 ms | 20.365 ms ± 1.1933 ms | 16.123 ms ± 0.1366 ms | 1.38, 1.45, 1.32 | 363.33 KB |

## The costs the notes left unmeasured (head, JIT, one run of three launches)

The ratio is against the first row of each class at the same `Count`.

| Row | Mean ± Error | Ratio | Allocated |
|---|---:|---:|---:|
| CascadePassBenchmarks.CascadePass, 1 | 29.87 ns ± 0.210 ns | 0.34 | - |
| CascadePassBenchmarks.CascadePass, 100 | 1,910.05 ns ± 77.329 ns | 0.46 | - |
| CascadePassBenchmarks.CascadePass, 1000 | 18,907.40 ns ± 524.881 ns | 0.44 | - |
| CascadePassBenchmarks.Flush, 1 | 86.99 ns ± 0.733 ns | 1.00 | - |
| CascadePassBenchmarks.Flush, 100 | 4,189.13 ns ± 82.229 ns | 1.00 | - |
| CascadePassBenchmarks.Flush, 1000 | 42,752.62 ns ± 370.347 ns | 1.00 | - |
| CheckedWriteLookaheadBenchmarks.FirstWrite, 10 | 72.15 ns ± 0.918 ns | 1.00 | - |
| CheckedWriteLookaheadBenchmarks.FirstWrite, 100 | 587.05 ns ± 7.118 ns | 1.00 | - |
| CheckedWriteLookaheadBenchmarks.FirstWrite, 1000 | 6,273.95 ns ± 127.573 ns | 1.00 | - |
| CheckedWriteLookaheadBenchmarks.FirstWriteAndLookahead, 10 | 251.62 ns ± 1.469 ns | 3.49 | - |
| CheckedWriteLookaheadBenchmarks.FirstWriteAndLookahead, 100 | 2,375.04 ns ± 61.890 ns | 4.05 | - |
| CheckedWriteLookaheadBenchmarks.FirstWriteAndLookahead, 1000 | 25,290.21 ns ± 61.322 ns | 4.04 | - |
| CollectionAttachBenchmarks.Hydrate | 54.81 ns ± 0.321 ns | 1.00 | 184 B |
| CollectionAttachBenchmarks.HydrateAndAttach | 69.25 ns ± 1.078 ns | 1.26 | 248 B |
| ImplicitTransactionBenchmarks.AtomicBatch, 10 | 382.0 μs ± 5.01 μs | 1.00 | 8.31 KB |
| ImplicitTransactionBenchmarks.AtomicBatch, 100 | 3,173.8 μs ± 82.06 μs | 1.00 | 68.41 KB |
| ImplicitTransactionBenchmarks.BatchInTransaction, 10 | 433.1 μs ± 4.44 μs | 1.13 | 8.63 KB |
| ImplicitTransactionBenchmarks.BatchInTransaction, 100 | 3,061.8 μs ± 33.75 μs | 0.97 | 68.73 KB |
| TenantOwnershipScanBenchmarks.Global, 10 | 4.394 ns ± 0.0406 ns | 0.16 | - |
| TenantOwnershipScanBenchmarks.Global, 100 | 4.355 ns ± 0.0366 ns | 0.02 | - |
| TenantOwnershipScanBenchmarks.Global, 1000 | 4.424 ns ± 0.0654 ns | 0.002 | - |
| TenantOwnershipScanBenchmarks.TenantOwned, 10 | 27.179 ns ± 0.1299 ns | 1.00 | - |
| TenantOwnershipScanBenchmarks.TenantOwned, 100 | 245.655 ns ± 0.2453 ns | 1.00 | - |
| TenantOwnershipScanBenchmarks.TenantOwned, 1000 | 2,388.221 ns ± 92.2403 ns | 1.005 | - |

Derived from the table (means): the bag is 69.25 − 54.81 = 14.4 ns and 248 − 184 = 64 B per order.
The cascade pass is (18,907 − 29.9) / 999 ≈ 18.9 ns per further order, the whole clean flush
(42,753 − 87.0) / 999 ≈ 42.7 ns. The lookahead adds 179.5 ns at 10 orders, 1,788 ns at 100 and
19,016 ns at 1000, about 19 ns per clean order. The implicit transaction adds 51.1 µs at 10 updates
and −112 µs at 100: the transaction row was faster, by more than the atomic row's error
(±82.06 µs) but within the two errors combined (±82.06 and ±33.75 µs). One run cannot tell that
from noise, so it reads as no cost at 100, not as a gain. The tenant scan is 27.2 ns at 10
entries, 2,388 ns at 1000 (about 2.4 ns per entry), and 4.4 ns at any size when only global
entities are tracked.

What each new benchmark times:

- `CollectionAttachBenchmarks`: the generated `ReadId` and `Hydrate` on an in-memory row, with and
  without `AttachLoaders(..., EntityOrigin.Loaded)` as the tracker calls it; the session's loaders
  are created once in the setup, as a session creates them on its first row.
- `CascadePassBenchmarks`: a session holding N loaded, unchanged orders whose lines were never read;
  `CascadePass` runs a `CollectionCascadePass` over the session's own trackers (reached through
  `UnsafeAccessor`), `Flush` the whole clean flush of the same session.
- `CheckedWriteLookaheadBenchmarks`: N loaded, unchanged orders and two new ones, so the first write
  is an insert (the worst case: nothing is checked, every loaded order's changes are computed).
  `FirstWrite` is the cursor's first `Next`, `FirstWriteAndLookahead` adds the checked-write
  question of `Session.ProfileOf` (not its `HasNext`, which stops at the second insert); both put the write back with `RejectWrites`.
- `ImplicitTransactionBenchmarks`: Npgsql alone, N `UPDATE`s of the notes in one `NpgsqlBatch`,
  without a transaction or between `BeginTransaction` (which Npgsql sends with the batch) and
  `Commit`, on a pooled connection opened per operation.
- `TenantOwnershipScanBenchmarks` (commit `1770851` on branch `perf/tenancy-audit`, which is
  `origin/feat/multi-tenancy` at `43e362e` plus this harness repair; not in this branch; if that
  branch is abandoned, those rows cannot be reproduced from this tree): `BeginFlush` and `VerifyOwnership` over a tenant session tracking N new
  tenant-owned notes (a benchmark-only mapping) or N new global orders. A flush runs it once; each
  native statement of the autocommit stream runs it again (`VerifyStreamOwnership`).
  These rows were measured on `perf/tenancy-audit` (`1770851` over `43e362e` of
  `feat/multi-tenancy`), an implementation from before the squash merge of multi-tenancy into
  `main`, and were not re-run on `main`.

## Findings, by impact

1. **The flush of a session with nothing to write costs 3.6 times as much (+61.8 ns for one order,
   about 43 ns per tracked order on head).** Cause, from the code and the split above:
   - The cascade pass (ADR-0009, Decision 5): 29.9 ns for one order, about 19 ns per further
     order. It runs whenever a tracked type owns collections, even when no bag was touched. For
     each live entry it builds a `CollectionCascade`, calls the generated `CascadeCollections`, then
     `AssociationLoaders.Collection<T>` (a type switch over an `object` slot),
     `CollectionCascadePass.Visit`, `OwnBag` and `PersistentBag<T>.Adopt`, only to find
     `Modified` false. `NextRound` also copies `_toLoad` with `ToArray` (no allocation when empty).
   - The rest, about 33 ns for one order (86.99 − 29.87 ns in the new-costs run, against base's
     24.02 ns in the comparison runs), is not isolated. By reading: the pending-write cursor
     now walks the trackers once per write kind (`FlushOrder`: inserts, updates, deletes), where
     base walked them once, so a clean flush scans the entry states three times and makes three
     virtual `NextWrite` calls per tracker; `Changes` compares one more field (the customer key);
     `HasCollectionOwners` and `_cascade?.Accepted()` add checks.
   - Who pays: every `Flush`, every commit, and every auto-flush before a query (`FlushMode.Auto`,
     the default). For a session holding 1000 loaded orders, a flush with nothing to write costs
     about 43 µs, which an auto-flushing query pays before its round trip.
2. **Many-write flushes at 100 writes, probably slower; cause not isolated.** P50: inserts +10.88%
   and +13.80% (about 0.23 and 0.29 ms per 100) against +4.74% for EF Core; updates +32.53% and
   +8.93% (about 3.7 and 1.0 ms per 100) against −6.66% for EF Core. Torpor allocates about 494 B
   more per inserted order and 813 B more per loaded and updated order than on base, in every round,
   against 40 to 80 B for EF Core, whose allocation varies between rounds. The implicit
   transaction is not the cause at 100 writes (finding 6). The CPU costs measured here (bag,
   cascade pass; the lookahead, which `UpdateMany` skips because its first write is a versioned
   update, and which `InsertMany` runs over a session holding no loaded entity) add well under
   1 µs per order, far less than the gaps above, so the rest is in code this
   audit did not time. Candidates from the code: the two version parameters and the version
   predicate of each `UPDATE`; `StaleWriteChecks`, a `List` of every versioned write of the batch;
   `AdvanceVersion` and a second `Capture` per updated order in `AcceptWrites`; for inserts, the
   ninth parameter (a typed null) and, per new order, the cascade pass in `Added` mode (`Touch`,
   the back-reference check, the orphan snapshot), which `CascadePassBenchmarks` does not cover.
   Re-measured on a later `main`, phase by phase: note 0014.
3. **The checked-write lookahead costs about 19 ns per clean versioned entity**, in the flushes it
   runs in: several writes, no transaction, a versioned tracker, and a first write that is not
   itself checked (an insert). It computes `Changes` for every loaded entity of each versioned
   tracker until it finds one dirty; the flush then computes them again. A flush whose first write
   is a versioned update or delete answers from that write and skips the scan.
4. **Per session, about 0.9 KB more for a get by id.** `GetByIdBenchmarks` allocates 5.01 KB on
   head against 4.05 KB (Dapper.AOT: +0.08 KB, the larger `Order`). Of the 0.96 KB, 80 B is the
   domain object and 64 B the bag (measured); the rest is per session, by reading: the tracker's
   `AssociationLoaders` and its two slot arrays, a new `CollectionSupport` and
   `CollectionOwnerKey` per tracker (`EntityModel.CollectionSupportOf`, rebuilt for every session
   although both are immutable), the reference loader's closure and delegate and the
   `SessionCollectionLoader`, created on the first hydrated order, `FlushOrder`, and the entry
   table's two new arrays (`_ids`, `_unseen`). Its time cost is below what the end-to-end rows
   resolve.
5. **The bag: 14.4 ns and 64 B per hydrated `Order`**, about 4% of reading the same order from an
   Npgsql row (348 to 376 ns). Hydration also allocates the domain's `List<OrderLine>` from the
   field initializer and discards it (ADR-0009, Decision 2); that list is part of the 80 B the
   hand-written rows pay too. In the Npgsql row benchmarks the staged path, the only one that wires
   the bag, rose 60.3 ns against 22.9 ns for `TorporMaterialize`, consistent with the bag plus the
   ninth column.
6. **The implicit transaction: +51 µs at 10 updates (+13%), no cost found at 100.** Npgsql
   sends `BEGIN` with the batch, so the cost is the `COMMIT` round trip, which a large batch hides.
7. **The tenant ownership scan: about 2.4 ns per tenant-owned entry**, per flush and again per
   native statement of the autocommit stream; 4.4 ns flat when every tracked type is global. A
   session holding 1000 tenant-owned entities pays 2.4 µs per stream statement.

Checked and not supported: that the nullable foreign key `orders.customer_id` explains the slower
inserts. Server-side, 200,000 `INSERT ... SELECT` rows into a table with and without that foreign
key (NULL values, same container settings) took 663 and 764 ms, then 1,159 and 1,051 ms, then
1,251 and 1,445 ms for the table without and with the key, alternating: no consistent cost.

Identity-map hit: `TorporGet` unchanged (30.20 and 30.30 ns P50 medians); `TorporGetAsync` +2.4 ns
(+7.04%, with a base round at 41.18 ns), not investigated.

## Recommendations

| # | Change | Expected gain | Contract cost |
|---|---|---|---|
| 1 | Generate a fast path in `CascadeCollections`: when the field already holds this owner's `PersistentBag` and it is not `Modified`, return before calling `CollectionCascade.Visit` (finding 1). | Most of the 19 ns per loaded owner; an estimate, not measured. | None for users: the generated code's binary contract changes, which is allowed before 1.0. A replaced list still reaches `Visit` and is refused as today. |
| 2 | Count new and removed entries per tracker (kept on each state change), so the insert and delete steps of the cursor skip a tracker with none (finding 1). | Two of the three state scans of a clean flush. One scan is measured: `FirstWrite` in `CheckedWriteLookaheadBenchmarks` walks the insert step over N loaded orders before it reaches the new ones, 72 ns at 10 and 6,274 ns at 1000, about 6 ns per entry. For one order, at most the unexplained 33 ns. | None: internal. |
| 3 | Keep the `ColumnSet`s the lookahead computes, in a per-entry array that the flush's `NextWrite` reuses (finding 3). | About 19 ns per clean versioned entity in the flushes that run the lookahead. | Internal, but a converter that changes another entity while the batch is filled would no longer be seen by that flush (it is today); document it or keep the recomputation for entries a converter touched. |
| 4 | Cache `CollectionSupport` (and its `CollectionOwnerKey`) in `CompiledEntity` instead of building it per tracker (finding 4). | Two small objects per session per collection-owning type; no measurable time. | None: internal, immutable. |
| 5 | Before fixing finding 2, profile `InsertMany` and `UpdateMany` at 100 on head (allocation and CPU sampling) and add a load-modify-flush and update-many of an unversioned entity, the gate ADR-0010 asked for. | Locates the 0.2 to 3.7 ms per 100 writes. | None. |
| 6 | For Npgsql only, keep a versioned multi-write flush in one atomic batch by making a stale write fail inside it (for example `WITH w AS (UPDATE ... RETURNING 1) SELECT 1 / count(*) FROM w`, whose division by zero aborts PostgreSQL's implicit transaction) (finding 6). | The `COMMIT` round trip: about 51 µs at 10 writes here, none at 100. | High: provider-specific statements, a driver error to map back to `StaleObjectStateException` by batch position, different SQL in logs; an amendment to ADR-0010. Not recommended until a workload shows the round trip matters. |
| 7 | Accept the bag (finding 5) and the tenant scan (finding 7). | — | Removing the bag would drop lazy collections (ADR-0009); the scan is the isolation guarantee of ADR-0013. |

## Reproduce

```bash
git worktree add ~/torpor-base f0588e9
git worktree add ~/torpor-head bafa85f   # the measured head; later trees seed children (SeedChildren) and measure other work
# per round, alternating which side goes first, in each tree:
scripts/run-benchmarks.sh --filter '*GetById*.Torpor' '*GetById*.DapperAot' \
  '*IdentityMapHit*.Torpor*' '*LoadModifyFlush*.Torpor' '*LoadModifyFlush*.DapperAot' \
  '*HydrationBenchmarks.Torpor*' '*HydrationBenchmarks.HandWrittenDbDataReader' \
  '*NpgsqlRow*.Torpor*' '*NpgsqlRow*.HandWrittenDbDataReader' '*InsertMany*.Torpor' \
  '*UpdateMany*.Torpor' '*CleanFlush*.Torpor*' '*UnchangedFlush*.Torpor' '*LoadManyById*.Torpor' \
  '*UniqueResult*.Torpor' '*ExecuteUpdate*.Torpor' --launchCount 3 --maxIterationCount 20
# control set, same way:
scripts/run-benchmarks.sh --filter '*LoadManyById*.Torpor' '*LoadManyById*.DapperAot' \
  '*UnchangedFlush*.Torpor' '*UnchangedFlush*.DapperAot' '*UniqueResult*.Torpor' \
  '*UniqueResult*.DapperAot' '*ExecuteUpdate*.Torpor' '*ExecuteUpdate*.DapperAot' \
  '*InsertMany*' '*UpdateMany*' --launchCount 3 --maxIterationCount 20
# then scripts/compare-benchmarks.sh over a folder laid out as {base,head}/round-N/.
# New costs, on this branch (and TenantOwnership on perf/tenancy-audit):
scripts/run-benchmarks.sh --filter '*CollectionAttach*' '*CascadePass*' \
  '*CheckedWriteLookahead*' '*ImplicitTransaction*' --launchCount 3 --maxIterationCount 20
```
