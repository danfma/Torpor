# Benchmark 0019: the stateless session (ADR-0033)

MVP 2's stateless session ([ADR-0033](../adr/0033-stateless-session.md)) has no identity map, no
snapshots, no dirty check, and no cascade, and [ADR-0032](../adr/0032-read-only-entities.md) adds
`SetReadOnly(true)` to `ISession`. This note records the four cloud benchmark runs measuring bulk
inserts, write-only updates, whole-cycle load/change/write, and large read listings against
`ISession` and NHibernate `5.7.1`.

Written on 2026-12-17. **Development notes, not a public claim.**

**Read this first.**

- **Bulk inserts (`InsertMultipleAsync`):** lightest contender at both sizes (`2.12 MB`, `0.82×`
  at 1,000; `21.14 MB`, `0.77×` at 10,000 against `ISession.Add` + `Flush`, with `-` in Gen1/Gen2 at
  10,000). Time is a firm win at 1,000 (`36.85 ms` vs `39.48 ms`, `0.93×`), whereas at 10,000 the
  means overlap (`367.28 ± 7.29 ms` vs `379.77 ± 7.55 ms`, `0.97×`), making 10,000 a memory win
  only. Single stateless inserts in a loop are `3.21×`–`3.48×` slower than `InsertMultipleAsync`
  (`3.00×`–`3.38×` slower than `ISession`).
- **Whole-cycle load, change, and write (`StatelessUpdateLoadedBenchmarks`):** `TorporStatelessMultiple`
  is `1.11×`–`1.12×` (`11%`–`12%`) slower than `ISession` (`ISession` is about `10%` faster:
  `89.18 ms` vs `99.01 ms` at 1,000; `856.77 ms` vs `956.32 ms` at 10,000) and allocates `1.57×`
  (`2.67 MB` vs `1.7 MB`; `26.66 MB` vs `16.93 MB`). Stateless loading saves memory on the read,
  but with no snapshot each `UPDATE` sends all 8 updatable columns plus 2 `WHERE` parameters (10
  `NpgsqlParameter`s per command) instead of the 2 changed columns plus 2 `WHERE` parameters (4
  `NpgsqlParameter`s per command); those 6 extra parameters per row explain the higher allocation
  (outweighing the load-side savings), and the `11%`–`12%` time gap is consistent with sending 8
  columns instead of 2 (time cost not isolated).
- **Write-only update (`StatelessUpdateBenchmarks`) is not a whole-cycle comparison:** its `ISession`
  baseline opens, loads, and mutates orders outside the clock, so its `Allocated` (`1.03 MB` /
  `10.23 MB`) excludes tracking and snapshot memory; the table isolates only the 2-column vs
  8-column write phase (`1.13×` time and `2.25×` write-batch allocation for `UpdateMultipleAsync`).
- **Large reads (`StatelessListBenchmarks`, `ReadOnlyListBenchmarks`):** at 1,000 orders reading all 9
  mapped columns through `ICriteria<Order>`, `Stateless` takes `0.78×` time and `0.69×` allocated
  against `Tracked` (`2.058 ms` / `727.7 KB` vs `2.651 ms` / `1050.74 KB`), ahead of `ReadOnly`
  (`0.85×` time, `0.90×` allocated). `Dto` (`0.53×` time, `0.20×` allocated) is not apples-to-apples:
  it reads only 4 summary columns through native SQL `WHERE id = ANY($1)` into `OrderSummary`.
- **Single stateless writes in a loop lose everywhere:** against `TorporStatelessMultiple`, single
  `Insert` / `Update` calls in one transaction are `1.87×`–`3.48×` slower (`3.21×` and `3.48×` on
  insert, `1.97×` and `1.87×` on write-only update, `1.91×` and `1.89×` on load-change-write) and
  allocate more.
- **Single launch per benchmark, JIT only, loopback PostgreSQL:** each run used one cloud sandbox
  with `LaunchCount = 1`, so small time differences are within single-launch jitter (for instance,
  `Tracked` at `Count = 1000` in the same list run measured `2.651 ms` in `StatelessListBenchmarks`
  and `2,439.7 μs` in `ReadOnlyListBenchmarks`, with near-identical allocations of `1050.74 KB` and
  `1050.61 KB`, a difference of `0.13 KB` or `0.01%`).

## Machine and method

| Item | Value |
|---|---|
| Sandbox | `sbx --cloud large` (one fresh sandbox per run): 8 vCPUs, 15 GiB RAM, AMD EPYC 2.65GHz, Linux (`Docker Hardened Images/Debian GNU/Linux 13 (trixie)`), Docker 29.10.1 |
| PostgreSQL | `postgres:17-alpine` (`PostgreSQL 17.12 on x86_64-pc-linux-musl`, 64-bit) in a fresh container per run, limited to 2 CPUs (`NanoCpus=2000000000`) and 2 GiB (`Memory=2147483648`) |
| .NET & packages | .NET runtime `10.0.16` (`10.0.1626.57010`, X64 RyuJIT x86-64-v3, JIT only), SDK `11.0.100`, BenchmarkDotNet `0.15.8` (`MemoryDiagnoser`), Npgsql `11.0.0`, NHibernate `5.7.1` |
| Jobs | Write classes (`StatelessWriteBenchmarks` subclasses) use `[InvocationCount(1, 1)]` (per-iteration setup, cleanup, and `VACUUM orders`, 1 launch, adaptive iterations); list classes use BenchmarkDotNet `DefaultJob` (1 launch, adaptive iterations) |
| Run 1 — insert | `main` at `74ab3c7`, artifact `torpor-bench-20261217-020808-65022-16690`: `StatelessInsertBenchmarks` (10 benchmarks, 7m30s total) |
| Run 2 — update | `main` at `74ab3c7`, artifact `torpor-bench-20261217-020828-65868-16903`: `StatelessUpdateBenchmarks` (10 benchmarks, 7m37s total) |
| Run 3 — list | `main` at `ad296d3`, artifact `torpor-bench-20261217-132155-22494-28848`: `ReadOnlyListBenchmarks` and `StatelessListBenchmarks` (16 benchmarks, 7m37s total) |
| Run 4 — load & update | `main` at `ad296d3`, artifact `torpor-bench-20261217-132215-23317-2228`: `StatelessUpdateLoadedBenchmarks` (10 benchmarks, 6m15s total) |

Artifact folders live under `BenchmarkDotNet.Artifacts/cloud/` (git-ignored).

**Verification and contender setup.** Before measuring, `StatelessWriteVerification` verified every
write contender over 1,200 orders (crossing NHibernate's batch size of 1,000): identical stored
columns on insert, all-or-nothing rollback when the last statement fails, one `UPDATE` per row with
optimistic version checking (a stale row aborts all writes), and for `StatelessUpdateLoadedBenchmarks`
1 non-`UPDATE` statement followed by 1,200 `UPDATE`s in a single PostgreSQL transaction (`xmin`).
`StatelessListVerification` verified that all four `StatelessListBenchmarks` contenders read 1,000
identical rows in order.

For the write benchmarks, NHibernate uses `OrderHibernateMapping.WriteMapping` (mapping all 9 columns
of `orders` with `<version>`), unbatched in `NHibernateStateless` and configured with
`adonet.batch_size = 1000` and `adonet.batch_versioned_data = true` in `NHibernateStatelessBatched`.
For `ReadOnlyListBenchmarks`, `NHibernate` uses `OrderHibernateMapping.Mapping`, which maps 8 columns
and omits `customer_id`, with `SetReadOnly(true)` on a stateful session. BenchmarkDotNet reported
`MultimodalDistribution` on `StatelessInsertBenchmarks.TorporStatelessMultiple` and
`NHibernateStatelessBatched` (the summary warnings do not name `Count`), and `MinIterationTime`
(< 100 ms) at `Count = 1000` on `Torpor` and `TorporStatelessMultiple` in all three write classes and
on `NHibernateStatelessBatched` in `StatelessInsertBenchmarks` and `StatelessUpdateBenchmarks`; Run 3
(lists) reported no warnings.

## 1. Bulk inserts (`StatelessInsertBenchmarks`)

All five contenders start with N pre-built `Order` instances and insert all 9 mapped columns in one
transaction (`74ab3c7`). The comparison is apples-to-apples.

| Method                     | Count | Mean        | Error     | StdDev    | Median      | P50         | P95         | P99         | Ratio | RatioSD | Gen0      | Gen1      | Gen2      | Allocated | Alloc Ratio |
|--------------------------- |------ |------------:|----------:|----------:|------------:|------------:|------------:|------------:|------:|--------:|----------:|----------:|----------:|----------:|------------:|
| **Torpor**                     | **1000**  |    **39.48 ms** |  **0.762 ms** |  **1.117 ms** |    **39.25 ms** |    **39.25 ms** |    **40.86 ms** |    **42.54 ms** |  **1.00** |    **0.04** |         **-** |         **-** |         **-** |   **2.58 MB** |        **1.00** |
| TorporStatelessSingle      | 1000  |   118.33 ms |  3.030 ms |  8.790 ms |   116.50 ms |   116.50 ms |   135.79 ms |   143.28 ms |  3.00 |    0.24 |         - |         - |         - |   2.77 MB |        1.07 |
| TorporStatelessMultiple    | 1000  |    36.85 ms |  0.733 ms |  1.757 ms |    36.25 ms |    36.25 ms |    39.79 ms |    41.17 ms |  0.93 |    0.05 |         - |         - |         - |   2.12 MB |        0.82 |
| NHibernateStateless        | 1000  |   119.79 ms |  2.382 ms |  6.758 ms |   119.05 ms |   119.05 ms |   132.02 ms |   136.67 ms |  3.04 |    0.19 |         - |         - |         - |   2.87 MB |        1.11 |
| NHibernateStatelessBatched | 1000  |    42.93 ms |  0.804 ms |  2.201 ms |    42.99 ms |    42.99 ms |    46.82 ms |    48.68 ms |  1.09 |    0.06 |         - |         - |         - |  11.12 MB |        4.31 |
|                            |       |             |           |           |             |             |             |             |       |         |           |           |           |           |             |
| **Torpor**                     | **10000** |   **379.77 ms** |  **7.548 ms** | **16.568 ms** |   **381.45 ms** |   **381.45 ms** |   **405.01 ms** |   **408.01 ms** |  **1.00** |    **0.06** | **2000.0000** | **1000.0000** | **1000.0000** |  **27.37 MB** |        **1.00** |
| TorporStatelessSingle      | 10000 | 1,279.70 ms | 25.515 ms | 49.766 ms | 1,292.27 ms | 1,292.27 ms | 1,351.80 ms | 1,392.03 ms |  3.38 |    0.20 | 1000.0000 |         - |         - |   27.7 MB |        1.01 |
| TorporStatelessMultiple    | 10000 |   367.28 ms |  7.294 ms | 12.583 ms |   372.18 ms |   372.18 ms |   384.31 ms |   388.33 ms |  0.97 |    0.05 | 1000.0000 |         - |         - |  21.14 MB |        0.77 |
| NHibernateStateless        | 10000 | 1,356.93 ms | 27.113 ms | 68.021 ms | 1,361.25 ms | 1,361.25 ms | 1,463.77 ms | 1,501.64 ms |  3.58 |    0.24 | 1000.0000 |         - |         - |  28.62 MB |        1.05 |
| NHibernateStatelessBatched | 10000 |   486.71 ms |  9.702 ms | 18.459 ms |   488.25 ms |   488.25 ms |   514.39 ms |   522.39 ms |  1.28 |    0.07 | 8000.0000 | 6000.0000 | 4000.0000 | 103.03 MB |        3.76 |

- **`InsertMultipleAsync` (`TorporStatelessMultiple`)** allocates 18% less at 1,000 (`2.12 MB` vs
  `2.58 MB`) and 23% less at 10,000 (`21.14 MB` vs `27.37 MB`, saving `6.23 MB`, with `-` in Gen1 and
  Gen2). Time is a firm win at 1,000 (`36.85 ± 0.73 ms` vs `39.48 ± 0.76 ms`, `0.93×`), while at
  10,000 the means overlap within the 99.9% error intervals (`367.28 ± 7.29 ms` vs
  `379.77 ± 7.55 ms`, `0.97×`), making 10,000 a memory win only.
- **Single inserts in one transaction (`TorporStatelessSingle`, `NHibernateStateless`)** pay N round
  trips and run `3.00×`–`3.58×` slower than `Torpor` (`TorporStatelessSingle` is `3.21×` slower than
  `TorporStatelessMultiple` at 1,000 and `3.48×` slower at 10,000). `TorporStatelessSingle` also
  allocates slightly more than `ISession.Add` + `FlushAsync` (`1.07×` and `1.01×`), inferred from
  per-call command and parameter state rather than isolated by an allocation probe.
- **Batched NHibernate (`NHibernateStatelessBatched`)** is slower (`1.09×`–`1.28×` vs `Torpor`,
  `1.16×`–`1.33×` vs `TorporStatelessMultiple`) and allocates `4.87×`–`5.25×` what
  `TorporStatelessMultiple` allocates, recording 8,000/6,000/4,000 Gen0/Gen1/Gen2 collections per
  1,000 operations at `N = 10000`.

## 2. Write-only updates (`StatelessUpdateBenchmarks`)

Measures updating N existing orders whose `Notes` changed (`74ab3c7`), checking the row's version in
one commit.

| Method                     | Count | Mean        | Error     | StdDev    | P50         | P95         | P99         | Ratio | RatioSD | Gen0      | Gen1      | Gen2      | Allocated | Alloc Ratio |
|--------------------------- |------ |------------:|----------:|----------:|------------:|------------:|------------:|------:|--------:|----------:|----------:|----------:|----------:|------------:|
| **Torpor**                     | **1000**  |    **85.03 ms** |  **0.909 ms** |  **0.759 ms** |    **85.09 ms** |    **86.01 ms** |    **86.06 ms** |  **1.00** |    **0.01** |         **-** |         **-** |         **-** |   **1.03 MB** |        **1.00** |
| TorporStatelessSingle      | 1000  |   188.72 ms |  3.749 ms |  9.544 ms |   187.68 ms |   205.30 ms |   211.64 ms |  2.22 |    0.11 |         - |         - |         - |   2.96 MB |        2.88 |
| TorporStatelessMultiple    | 1000  |    95.73 ms |  1.905 ms |  1.689 ms |    95.65 ms |    98.50 ms |    99.28 ms |  1.13 |    0.02 |         - |         - |         - |   2.31 MB |        2.25 |
| NHibernateStateless        | 1000  |   190.12 ms |  3.586 ms |  6.374 ms |   189.49 ms |   200.42 ms |   202.66 ms |  2.24 |    0.08 |         - |         - |         - |  10.07 MB |        9.78 |
| NHibernateStatelessBatched | 1000  |   103.42 ms |  1.921 ms |  2.629 ms |   102.52 ms |   106.88 ms |   111.74 ms |  1.22 |    0.03 |         - |         - |         - |  11.82 MB |       11.48 |
|                            |       |             |           |           |             |             |             |       |         |           |           |           |           |             |
| **Torpor**                     | **10000** |   **842.52 ms** | **12.697 ms** | **11.877 ms** |   **841.46 ms** |   **860.61 ms** |   **864.54 ms** |  **1.00** |    **0.02** |         **-** |         **-** |         **-** |  **10.23 MB** |        **1.00** |
| TorporStatelessSingle      | 10000 | 1,776.29 ms | 35.441 ms | 66.566 ms | 1,776.94 ms | 1,880.93 ms | 1,912.61 ms |  2.11 |    0.08 | 1000.0000 |         - |         - |   29.6 MB |        2.89 |
| TorporStatelessMultiple    | 10000 |   950.50 ms | 15.162 ms | 14.182 ms |   948.77 ms |   969.91 ms |   977.37 ms |  1.13 |    0.02 | 1000.0000 |         - |         - |  23.05 MB |        2.25 |
| NHibernateStateless        | 10000 | 2,004.53 ms | 39.916 ms | 70.951 ms | 2,018.62 ms | 2,106.51 ms | 2,142.36 ms |  2.38 |    0.09 | 6000.0000 |         - |         - | 100.57 MB |        9.83 |
| NHibernateStatelessBatched | 10000 | 1,077.97 ms | 10.551 ms |  9.353 ms | 1,075.77 ms | 1,093.18 ms | 1,094.41 ms |  1.28 |    0.02 | 9000.0000 | 8000.0000 | 4000.0000 | 109.94 MB |       10.75 |

**Why this comparison with `Torpor` is unfair in two ways:**

1. **The baseline loads outside the clock.** `[IterationSetup]` opens the `ISession`, loads every
   order by id, and annotates it; the measured call executes only `FlushAsync()` and session
   disposal. So `Torpor`'s `1.03 MB` / `10.23 MB` excludes the session's load, identity-map, and
   snapshot allocations (`Alloc Ratio` here is write-phase only, not whole-work). Section 3 puts the
   whole load-change-write cycle inside the clock for all five contenders.
2. **`ISession` writes 2 columns; the stateless contenders write 8.** Because `ISession` has a
   snapshot, each `UPDATE` binds only the 2 changed columns (`notes`, `version`) plus 2 `WHERE`
   parameters (`4` `NpgsqlParameter`s per command). `IStatelessSession` and NHibernate stateless have
   no snapshot and send all 8 updatable columns plus 2 `WHERE` parameters (`10` `NpgsqlParameter`s per
   command).

Those 6 extra `NpgsqlParameter` instances per row explain the `+1.28 MB` at 1,000 rows (`2.31 MB` vs
`1.03 MB`) and `+12.82 MB` at 10,000 rows (`23.05 MB` vs `10.23 MB`) added to the write batch (`2.25×`
the tracked flush's write batch). `TorporStatelessMultiple` also ran `1.13×` as long, which is
consistent with sending 8 columns instead of 2, though the time cost of the extra parameters was not
isolated. `TorporStatelessSingle` ran `1.97×` slower at 1,000 and `1.87×` slower at 10,000 than
`TorporStatelessMultiple` (`2.22×` and `2.11×` vs `Torpor`).

## 3. Load, change, and write (`StatelessUpdateLoadedBenchmarks`)

All five contenders execute the whole job inside the clock (`ad296d3`): open a session, query N
orders by `OrderNumber` ordered by `id`, annotate `Notes` on every order, and update every row with a
version check in one transaction.

| Method                     | Count | Mean        | Error     | StdDev    | Median      | P50         | P95         | P99         | Ratio | RatioSD | Gen0       | Gen1      | Gen2      | Allocated | Alloc Ratio |
|--------------------------- |------ |------------:|----------:|----------:|------------:|------------:|------------:|------------:|------:|--------:|-----------:|----------:|----------:|----------:|------------:|
| **Torpor**                     | **1000**  |    **89.18 ms** |  **1.285 ms** |  **2.383 ms** |    **88.20 ms** |    **88.20 ms** |    **92.99 ms** |    **96.02 ms** |  **1.00** |    **0.04** |          **-** |         **-** |         **-** |    **1.7 MB** |        **1.00** |
| TorporStatelessSingle      | 1000  |   189.48 ms |  4.479 ms | 13.065 ms |   190.30 ms |   190.30 ms |   212.04 ms |   214.86 ms |  2.13 |    0.16 |          - |         - |         - |   3.32 MB |        1.95 |
| TorporStatelessMultiple    | 1000  |    99.01 ms |  1.905 ms |  1.957 ms |    98.36 ms |    98.36 ms |   102.79 ms |   104.18 ms |  1.11 |    0.04 |          - |         - |         - |   2.67 MB |        1.57 |
| NHibernateStateless        | 1000  |   206.03 ms |  6.280 ms | 18.516 ms |   201.22 ms |   201.22 ms |   240.79 ms |   249.59 ms |  2.31 |    0.22 |          - |         - |         - |  12.43 MB |        7.30 |
| NHibernateStatelessBatched | 1000  |   107.00 ms |  2.090 ms |  3.549 ms |   105.76 ms |   105.76 ms |   114.55 ms |   117.64 ms |  1.20 |    0.05 |          - |         - |         - |  14.18 MB |        8.32 |
|                            |       |             |           |           |             |             |             |             |       |         |            |           |           |           |             |
| **Torpor**                     | **10000** |   **856.77 ms** | **11.748 ms** | **10.989 ms** |   **854.63 ms** |   **854.63 ms** |   **872.26 ms** |   **875.77 ms** |  **1.00** |    **0.02** |          **-** |         **-** |         **-** |  **16.93 MB** |        **1.00** |
| TorporStatelessSingle      | 10000 | 1,806.49 ms | 35.602 ms | 52.185 ms | 1,800.48 ms | 1,800.48 ms | 1,886.58 ms | 1,897.72 ms |  2.11 |    0.07 |  2000.0000 |         - |         - |  33.22 MB |        1.96 |
| TorporStatelessMultiple    | 10000 |   956.32 ms | 13.401 ms | 11.879 ms |   954.92 ms |   954.92 ms |   975.73 ms |   978.98 ms |  1.12 |    0.02 |  1000.0000 |         - |         - |  26.66 MB |        1.57 |
| NHibernateStateless        | 10000 | 1,973.53 ms | 39.352 ms | 45.318 ms | 1,957.27 ms | 1,957.27 ms | 2,042.02 ms | 2,059.12 ms |  2.30 |    0.06 |  7000.0000 | 1000.0000 |         - | 123.81 MB |        7.31 |
| NHibernateStatelessBatched | 10000 | 1,112.76 ms | 15.930 ms | 14.122 ms | 1,112.47 ms | 1,112.47 ms | 1,135.32 ms | 1,135.66 ms |  1.30 |    0.02 | 10000.0000 | 7000.0000 | 4000.0000 | 133.11 MB |        7.86 |

- **`TorporStatelessMultiple` is `11%`–`12%` slower than `ISession` (`ISession` is about `10%`
  faster) and allocates `1.57×` as much (`ISession` allocates `36%` less):** `TorporStatelessMultiple`
  runs at `1.11×` (`99.01 ms` vs `89.18 ms`) at 1,000 and `1.12×` (`956.32 ms` vs `856.77 ms`) at
  10,000, and allocates `2.67 MB` vs `1.7 MB` and `26.66 MB` vs `16.93 MB`.
- **Why:** stateless loading saves `~323 KB` at 1,000 rows (`~0.32 MB`, section 4), whereas sending
  6 extra `NpgsqlParameter` instances per `UPDATE` adds `+1.28 MB` at 1,000 rows (`+12.82 MB` at
  10,000, section 2), explaining the net `+0.97 MB` at 1,000 and `+9.73 MB` at 10,000 (`1.57×`)
  allocation. The `11%`–`12%` slower time is consistent with sending 8 columns instead of 2 (time
  cost not isolated). **No measured case here shows `IStatelessSession.UpdateMultiple` beating
  `ISession`**: this workload edits one field (`Notes` + version, 2 of 8 updatable columns); whether a
  stateless update catches up or wins when updating rows already held without a prior load, or when
  overwriting most columns, is a hypothesis and was not measured.
- **`TorporStatelessSingle`** is `2.11×`–`2.13×` slower than `Torpor` (`1.91×` slower than
  `TorporStatelessMultiple` at 1,000 and `1.89×` slower at 10,000) and allocates `1.95×`–`1.96×` the
  baseline. **`NHibernateStatelessBatched`** is `1.20×`–`1.30×` slower than `Torpor` and allocates
  `~5.0×`–`5.3×` what `TorporStatelessMultiple` allocates (`14.18 MB` vs `2.67 MB`; `133.11 MB` vs
  `26.66 MB`).

## 4. Read listings (`StatelessListBenchmarks` and `ReadOnlyListBenchmarks`)

Both classes ran in the same sandbox at `ad296d3`, opening a fresh session per call and listing
childless orders from `SeedOrders.FirstChildlessRow`.

### `StatelessListBenchmarks` (N = 1,000)

| Method    | Count | Mean     | Error     | StdDev    | P50      | P95      | P99     | Ratio | RatioSD | Gen0    | Gen1    | Gen2    | Allocated  | Alloc Ratio |
|---------- |------ |---------:|----------:|----------:|---------:|---------:|--------:|------:|--------:|--------:|--------:|--------:|-----------:|------------:|
| Tracked   | 1000  | 2.651 ms | 0.0522 ms | 0.1043 ms | 2.648 ms | 2.879 ms | 2.91 ms |  1.00 |    0.05 | 66.4063 | 62.5000 | 31.2500 | 1050.74 KB |        1.00 |
| ReadOnly  | 1000  | 2.239 ms | 0.0406 ms | 0.0608 ms | 2.224 ms | 2.337 ms | 2.39 ms |  0.85 |    0.04 | 54.6875 | 35.1563 |       - |  941.37 KB |        0.90 |
| Stateless | 1000  | 2.058 ms | 0.0409 ms | 0.0363 ms | 2.064 ms | 2.104 ms | 2.12 ms |  0.78 |    0.03 | 42.9688 | 19.5313 |       - |   727.7 KB |        0.69 |
| Dto       | 1000  | 1.414 ms | 0.0238 ms | 0.0199 ms | 1.414 ms | 1.439 ms | 1.45 ms |  0.53 |    0.02 | 11.7188 |  1.9531 |       - |  207.46 KB |        0.20 |

### `ReadOnlyListBenchmarks` (N = 10, 100, and 1,000)

| Method     | Count | Mean       | Error     | StdDev    | Median     | P50        | P95        | P99         | Ratio | RatioSD | Gen0     | Gen1     | Gen2    | Allocated  | Alloc Ratio |
|----------- |------ |-----------:|----------:|----------:|-----------:|-----------:|-----------:|------------:|------:|--------:|---------:|---------:|--------:|-----------:|------------:|
| **Tracked**    | **10**    |   **236.2 μs** |   **4.71 μs** |  **12.08 μs** |   **235.2 μs** |   **235.2 μs** |   **257.1 μs** |   **264.94 μs** |  **1.00** |    **0.07** |   **0.9766** |        **-** |       **-** |   **18.72 KB** |        **1.00** |
| ReadOnly   | 10    |   235.7 μs |   4.66 μs |   6.07 μs |   234.8 μs |   234.8 μs |   246.8 μs |   247.54 μs |  1.00 |    0.06 |   0.9766 |        - |       - |   17.84 KB |        0.95 |
| Dto        | 10    |   225.9 μs |   3.94 μs |   3.69 μs |   225.6 μs |   225.6 μs |   232.1 μs |   232.64 μs |  0.96 |    0.05 |        - |        - |       - |     5.6 KB |        0.30 |
| NHibernate | 10    |   327.4 μs |   5.75 μs |  12.85 μs |   322.8 μs |   322.8 μs |   352.0 μs |   362.74 μs |  1.39 |    0.09 |   5.8594 |        - |       - |  107.67 KB |        5.75 |
|            |       |            |           |           |            |            |            |             |       |         |          |          |         |            |             |
| **Tracked**    | **100**   |   **542.7 μs** |  **10.63 μs** |  **29.80 μs** |   **531.4 μs** |   **531.4 μs** |   **603.0 μs** |   **622.15 μs** |  **1.00** |    **0.08** |   **5.8594** |        **-** |       **-** |   **116.8 KB** |        **1.00** |
| ReadOnly   | 100   |   484.6 μs |   4.61 μs |   3.85 μs |   485.3 μs |   485.3 μs |   488.9 μs |   489.20 μs |  0.90 |    0.05 |   5.8594 |   0.9766 |       - |  106.08 KB |        0.91 |
| Dto        | 100   |   387.2 μs |   3.11 μs |   2.60 μs |   387.2 μs |   387.2 μs |   391.4 μs |   391.49 μs |  0.72 |    0.04 |   1.4648 |        - |       - |   24.32 KB |        0.21 |
| NHibernate | 100   |   932.3 μs |  13.26 μs |  11.08 μs |   935.1 μs |   935.1 μs |   945.2 μs |   945.58 μs |  1.72 |    0.09 |  39.0625 |  11.7188 |       - |  671.06 KB |        5.75 |
|            |       |            |           |           |            |            |            |             |       |         |          |          |         |            |             |
| **Tracked**    | **1000**  | **2,439.7 μs** |  **48.19 μs** |  **55.49 μs** | **2,439.2 μs** | **2,439.2 μs** | **2,507.4 μs** | **2,547.35 μs** |  **1.00** |    **0.03** |  **66.4063** |  **62.5000** | **31.2500** | **1050.61 KB** |        **1.00** |
| ReadOnly   | 1000  | 2,159.7 μs |  39.97 μs |  44.42 μs | 2,157.5 μs | 2,157.5 μs | 2,216.8 μs | 2,254.94 μs |  0.89 |    0.03 |  54.6875 |  35.1563 |       - |  941.33 KB |        0.90 |
| Dto        | 1000  | 1,413.6 μs |  27.57 μs |  29.50 μs | 1,419.6 μs | 1,419.6 μs | 1,448.6 μs | 1,455.32 μs |  0.58 |    0.02 |  11.7188 |   1.9531 |       - |  207.42 KB |        0.20 |
| NHibernate | 1000  | 7,700.6 μs | 280.29 μs | 795.13 μs | 7,480.9 μs | 7,480.9 μs | 9,388.3 μs | 9,566.47 μs |  3.16 |    0.33 | 375.0000 | 250.0000 |       - | 6146.86 KB |        5.85 |

- **`Tracked`, `ReadOnly`, and `Stateless` are apples-to-apples:** all three run the same
  `ICriteria<Order>` (`WHERE id IN (...) ORDER BY id`), hydrating all 9 mapped columns into `Order`.
  At 1,000 rows, `ReadOnly` cuts allocation by `~109 KB` (`0.90×`, no Gen2 recorded) and cuts time
  (`0.85×` in `StatelessListBenchmarks`, `0.89×` in `ReadOnlyListBenchmarks`); `Stateless` cuts
  allocation by `~323 KB` (`0.69×` vs `Tracked`, `0.77×` vs `ReadOnly`) and runs in `0.78×`
  (`2.058 ms`). Attributions of those savings to omitting snapshots (`ReadOnly`) and omitting the
  tracker, entry table, identity map, and session-bound loaders (`Stateless`) are inferences from
  the design: phase-by-phase byte attribution was not measured in these runs.
- **`Dto` is not apples-to-apples with entity reads:** it reads only **4 columns** (`number`,
  `status`, `notes`, `total_amount`) through native SQL `WHERE id = ANY($1) ORDER BY id` with
  `AliasToBean<OrderSummary>()`, with a single array parameter rather than 1,000 `IN` parameters. That
  it omits entity wrappers (`PersistentBag`, `Reference`) is inferred from its SQL/DTO projection
  shape (not isolated by a probe).
- **`NHibernate` in `ReadOnlyListBenchmarks`** reads 8 columns (it omits `customer_id`) through
  `ISession` with `SetReadOnly(true)` and still takes `3.16×` tracked time and allocates `5.85×`
  tracked memory at `N = 1000`.
- **Single-launch jitter:** across the two classes in Run 3, the identical `Tracked(1000)` benchmark
  measured `2.651 ms` vs `2,439.7 μs` (`~8%` apart) with near-identical allocations (`1050.74 KB` vs
  `1050.61 KB`, a difference of `0.13 KB`, `0.01%`). Time differences below ~10% across separate runs
  or processes must be read with that spread in mind.

## Guidance

- **Bulk imports (new rows):** use `IStatelessSession.InsertMultiple` / `InsertMultipleAsync`. It
  allocated `18%`–`23%` less than `ISession.Add` + `Flush`, with a firm time win at 1,000 rows
  (`0.93×`) and overlapping means at 10,000 rows (`0.97×`, memory win `0.77×`, saving `6.23 MB`).
  The largest single call measured here is `10,000` rows (`21.14 MB`); chunk sizes and multi-batch
  imports were not measured.
- **Loading and editing existing rows:** use **`ISession`**. In the measured 2-of-8 column edit on
  loaded orders, `ISession` was about `10%` faster (`TorporStatelessMultiple` was `11%`–`12%`
  slower) and allocated `36%` less (`1.00×` vs `1.57×`). Calling `Clear()` or reopening sessions
  between batches on larger jobs was not measured here, and no measured case shows
  `IStatelessSession.UpdateMultiple` beating `ISession` (whether it wins when overwriting most
  columns or writing already-held rows without loading first is a hypothesis, not measured).
- **Large read-only queries and exports:** use a **DTO projection** (`CreateSQLQuery` or `[Sql]`
  with `AliasToBean`) when a subset of columns suffices (`0.53×` time and `0.20×` allocation at
  1,000 rows — noting that here `Dto` read **4 columns against 9** for the entity contenders); use
  **`IStatelessSession`** when full entities without identity or lazy collections are needed (`0.78×`
  time, `0.69×` allocation at 1,000 rows; only one 1,000-row listing was measured, not multi-page
  reads); use **`ISession` with `SetReadOnly(true)`** when identity or lazy associations are still
  needed (`0.85×`–`0.89×` time, `0.90×` allocation at 1,000 rows).
- **Never write with single stateless calls in a loop:** in these single-sandbox runs, calling
  `Insert` or `Update` one by one in a transaction was **`1.87×`–`3.48×` slower** than
  `TorporStatelessMultiple` (`3.21×` and `3.48×` on insert, `1.97×` and `1.87×` on write-only update,
  `1.91×` and `1.89×` on load-change-write) and allocated more. Always batch with `InsertMultiple`
  or `UpdateMultiple` (`Delete` and `DeleteMultiple` were not measured here).

## Reproduce

Run each class on a `large` cloud sandbox against `postgres:17-alpine`:

```bash
scripts/run-benchmarks-cloud.sh --size large -- --filter '*StatelessInsertBenchmarks*'
scripts/run-benchmarks-cloud.sh --size large -- --filter '*StatelessUpdateBenchmarks*'
scripts/run-benchmarks-cloud.sh --size large -- --filter '*StatelessUpdateLoadedBenchmarks*'
scripts/run-benchmarks-cloud.sh --size large -- --filter '*StatelessListBenchmarks*' '*ReadOnlyListBenchmarks*'
```
