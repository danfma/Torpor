# Benchmark 0019: the stateless session (ADR-0033)

MVP 2's stateless session ([ADR-0033](../adr/0033-stateless-session.md)) has no identity map, no
snapshots, no dirty check, and no cascade, and [ADR-0032](../adr/0032-read-only-entities.md) adds
`SetReadOnly(true)` to `ISession`. This note records the cloud benchmark runs measuring bulk
inserts, write-only updates, whole-cycle load/change/write, and large read listings against
`ISession` and NHibernate `5.7.1`, including Run 5 after `#142` switched stateless `UpdateMultiple`
to one PostgreSQL `UPDATE ... FROM unnest(...) WITH ORDINALITY ... RETURNING` statement.

Written on 2026-12-17; updated on 2026-12-21 with Run 5 for `#142` (`unnest` `UpdateMultiple`).
**Development notes, not a public claim.**

**Read this first.**

- **Bulk inserts (`InsertMultipleAsync`):** lightest contender at both sizes (`2.12 MB`, `0.82×`
  at 1,000; `21.14 MB`, `0.77×` at 10,000 against `ISession.Add` + `Flush`, with `-` in Gen1/Gen2 at
  10,000). Time is a firm win at 1,000 (`36.85 ms` vs `39.48 ms`, `0.93×`), whereas at 10,000 the
  means overlap (`367.28 ± 7.29 ms` vs `379.77 ± 7.55 ms`, `0.97×`), making 10,000 a memory win
  only. Single stateless inserts in a loop are `3.21×`–`3.48×` slower than `InsertMultipleAsync`
  (`3.00×`–`3.38×` slower than `ISession`).
- **Whole-cycle load, change, and write (`StatelessUpdateLoadedBenchmarks`, Run 5):** with `#142`
  sending one `UPDATE ... FROM unnest(...)` command instead of N commands in a batch,
  `TorporStatelessMultiple` flips from `1.11×`–`1.12×` slower and `1.57×` heavier (Run 4,
  `ad296d3`: `99.01 ms` / `2.67 MB` at 1,000; `956.32 ms` / `26.66 MB` at 10,000) to **`0.12×` time
  / `0.24×` alloc at 1,000** (`10.83 ms` / `420.42 KB` vs `Torpor`'s `89.86 ms` / `1,744.05 KB`) and
  **`0.10×` time / `0.26×` alloc at 10,000** (`81.96 ms` / `4,439.69 KB` vs `858.69 ms` /
  `17,339.55 KB`, zero Gen0/Gen1/Gen2). Against Run 4 before `#142`, that is `9.14×` faster and
  `6.50×` less allocation at 1,000, and `11.67×` faster and `6.15×` less allocation at 10,000.
- **Write-only update (`StatelessUpdateBenchmarks`, Run 5) is not a whole-cycle comparison:** its
  `ISession` baseline opens, loads, and mutates orders outside the clock, so its `Allocated`
  (`1,102.44 KB` / `10,475.73 KB`) excludes tracking and snapshot memory. Even on the write phase
  alone, `#142` drops `TorporStatelessMultiple` from `95.73 ms` / `2.31 MB` (1,000) and `950.50 ms`
  / `23.05 MB` (10,000) in Run 2 (`74ab3c7`) to **`10.86 ms` / `54.09 KB`** (`0.12×` time, `0.05×`
  alloc vs `Torpor`) and **`77.80 ms` / `476.89 KB`** (`0.09×` time, `0.05×` alloc, zero
  Gen0/Gen1/Gen2) — `12.22×` faster and `49.49×` less allocation at 10,000 than before `#142`.
- **Large reads (`StatelessListBenchmarks`, `ReadOnlyListBenchmarks`):** at 1,000 orders reading all 9
  mapped columns through `ICriteria<Order>`, `Stateless` takes `0.78×` time and `0.69×` allocated
  against `Tracked` (`2.058 ms` / `727.7 KB` vs `2.651 ms` / `1050.74 KB`), ahead of `ReadOnly`
  (`0.85×` time, `0.90×` allocated). `Dto` (`0.53×` time, `0.20×` allocated) is not apples-to-apples:
  it reads only 4 summary columns through native SQL `WHERE id = ANY($1)` into `OrderSummary`.
- **Single stateless writes in a loop lose everywhere:** against `TorporStatelessMultiple`, single
  `Insert` calls in one transaction are `3.21×`–`3.48×` slower, and after `#142` single `Update`
  calls are **`16.31×` and `22.40×` slower** on write-only update and **`16.19×` and `22.10×`
  slower** on load-change-write, allocating far more.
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
| Run 5 — update & load-update (`#142`) | `feat/142-stateless-unnest-update` at `035085d`, artifact `torpor-bench-20261221-151236-64839-18046`: `StatelessUpdateBenchmarks` (7m15s, 435.55s) and `StatelessUpdateLoadedBenchmarks` (4m09s, 249.83s), 20 benchmarks, 11m51s (711.4s) global total |

Artifact folders live under `BenchmarkDotNet.Artifacts/cloud/` (git-ignored).

**Verification and contender setup.** Before measuring, `StatelessWriteVerification` verified every
write contender over 1,200 orders (crossing NHibernate's batch size of 1,000): identical stored
columns on insert, all-or-nothing rollback when the last statement fails, optimistic version
checking (a stale row aborts all writes), and in Run 5 `Torpor stateless, multiple` sending
`1 UPDATE(s)` (down from `1,200` before `#142`; `ExpectedUpdates: 1` in `ContendersOf`, enforced
in both `VerifyUpdateAsync` and `VerifyLoadAndUpdateAsync`), while the remaining update contenders
send `1,200 UPDATE(s)` (with 1 non-`UPDATE` statement first in `StatelessUpdateLoadedBenchmarks`),
all in a single PostgreSQL transaction (`xmin`). `StatelessListVerification` verified that all four
`StatelessListBenchmarks` contenders read 1,000 identical rows in order.

For the write benchmarks, NHibernate uses `OrderHibernateMapping.WriteMapping` (mapping all 9 columns
of `orders` with `<version>`), unbatched in `NHibernateStateless` and configured with
`adonet.batch_size = 1000` and `adonet.batch_versioned_data = true` in `NHibernateStatelessBatched`.
For `ReadOnlyListBenchmarks`, `NHibernate` uses `OrderHibernateMapping.Mapping`, which maps 8 columns
and omits `customer_id`, with `SetReadOnly(true)` on a stateful session. For Runs 1–4,
BenchmarkDotNet reported `MultimodalDistribution` on
`StatelessInsertBenchmarks.TorporStatelessMultiple` and `NHibernateStatelessBatched` (the summary
warnings do not name `Count`), and `MinIterationTime` (< 100 ms) at `Count = 1000` on `Torpor` and
`TorporStatelessMultiple` in all three write classes and on `NHibernateStatelessBatched` in
`StatelessInsertBenchmarks` and `StatelessUpdateBenchmarks`; Run 3 (lists) reported no warnings.
For Run 5, BenchmarkDotNet reported `MinIterationTime` on `Torpor` (`86.328ms` / `87.11ms`) and
`TorporStatelessMultiple` (`8.389ms` and `69.202ms` / `9.413ms` and `79.372ms`) in both classes, and
`MultimodalDistribution` on `StatelessUpdateBenchmarks.NHibernateStateless` (`mValue = 3.2`).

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

Measures updating N existing orders whose `Notes` changed (Run 5, `035085d`), checking each row's
version in one commit.

| Method                     | Count | Mean        | Error     | StdDev    | Median       | P50          | P95         | P99         | Ratio | RatioSD | Gen0      | Gen1      | Gen2      | Allocated    | Alloc Ratio |
|--------------------------- |------ |------------:|----------:|----------:|-------------:|-------------:|------------:|------------:|------:|--------:|----------:|----------:|----------:|-------------:|------------:|
| **Torpor**                     | **1000**  |    **87.65 ms** |  **1.434 ms** |  **1.198 ms** |    **87.426 ms** |    **87.426 ms** |    **90.03 ms** |    **90.20 ms** |  **1.00** |    **0.02** |         **-** |         **-** |         **-** |   **1102.44 KB** |        **1.00** |
| TorporStatelessSingle      | 1000  |   177.12 ms |  3.531 ms |  6.970 ms |   175.702 ms |   175.702 ms |   190.03 ms |   194.20 ms |  2.02 |    0.08 |         - |         - |         - |   3049.41 KB |        2.77 |
| TorporStatelessMultiple    | 1000  |    10.86 ms |  1.087 ms |  3.084 ms |     9.181 ms |     9.181 ms |    16.90 ms |    19.63 ms |  0.12 |    0.04 |         - |         - |         - |     54.09 KB |        0.05 |
| NHibernateStateless        | 1000  |   189.38 ms |  3.740 ms |  7.294 ms |   188.084 ms |   188.084 ms |   202.55 ms |   204.55 ms |  2.16 |    0.09 |         - |         - |         - |  10311.67 KB |        9.35 |
| NHibernateStatelessBatched | 1000  |   103.10 ms |  2.007 ms |  2.941 ms |   101.946 ms |   101.946 ms |   109.65 ms |   111.58 ms |  1.18 |    0.04 |         - |         - |         - |  12103.93 KB |       10.98 |
|                            |       |             |           |           |              |              |             |             |       |         |           |           |           |              |             |
| **Torpor**                     | **10000** |   **857.75 ms** | **13.930 ms** | **13.030 ms** |   **857.884 ms** |   **857.884 ms** |   **879.88 ms** |   **886.59 ms** |  **1.00** |    **0.02** |         **-** |         **-** |         **-** |  **10475.73 KB** |        **1.00** |
| TorporStatelessSingle      | 10000 | 1,742.80 ms | 33.517 ms | 48.068 ms | 1,745.981 ms | 1,745.981 ms | 1,818.57 ms | 1,846.72 ms |  2.03 |    0.06 | 1000.0000 |         - |         - |  30471.28 KB |        2.91 |
| TorporStatelessMultiple    | 10000 |    77.80 ms |  2.490 ms |  7.145 ms |    74.876 ms |    74.876 ms |    93.37 ms |    96.86 ms |  0.09 |    0.01 |         - |         - |         - |    476.89 KB |        0.05 |
| NHibernateStateless        | 10000 | 1,908.10 ms | 37.892 ms | 82.375 ms | 1,890.618 ms | 1,890.618 ms | 2,039.08 ms | 2,072.87 ms |  2.23 |    0.10 | 6000.0000 |         - |         - | 103055.17 KB |        9.84 |
| NHibernateStatelessBatched | 10000 | 1,077.25 ms |  7.745 ms |  6.866 ms | 1,074.049 ms | 1,074.049 ms | 1,088.13 ms | 1,089.97 ms |  1.26 |    0.02 | 9000.0000 | 8000.0000 | 4000.0000 | 112575.84 KB |       10.75 |

**Before/after `#142` (`TorporStatelessMultiple`, Run 2 `74ab3c7` vs Run 5 `035085d`).** Before
`#142`, `TorporStatelessMultiple` sent N batched commands with 10 `NpgsqlParameter`s each:
`95.73 ms` / `2.31 MB` (`1.13×` time, `2.25×` alloc vs `Torpor`) at 1,000 rows, and `950.50 ms` /
`23.05 MB` (`1.13×` time, `2.25×` alloc, `1000.0000` Gen0) at 10,000 rows. With `#142`, it sends
one `UPDATE ... FROM unnest(...)` command with pooled column slices, running **`8.81×` faster**
with **`43.73×` less allocation** at 1,000 rows (`10.86 ms` / `54.09 KB`) and **`12.22×` faster**
with **`49.49×` less allocation** at 10,000 rows (`77.80 ms` / `476.89 KB`, zero Gen0/Gen1/Gen2).

**Why this comparison with `Torpor` is still asymmetric:**

1. **The baseline loads outside the clock.** `[IterationSetup]` opens the `ISession`, loads every
   order by id, and annotates it; the measured call executes only `FlushAsync()` and session
   disposal, so `Torpor`'s `1,102.44 KB` / `10,475.73 KB` excludes loading, identity-map, and
   snapshot allocations. Section 3 puts the whole cycle inside the clock for all five contenders.
2. **Command shape differs.** `ISession` sends N batched commands writing only the 2 changed columns
   plus 2 `WHERE` parameters (`4` `NpgsqlParameter`s per row). `IStatelessSession.UpdateMultiple`
   still writes all 8 updatable columns, but now as **1** `UPDATE ... FROM unnest(...)` statement
   with 10 pooled array slices, whereas `TorporStatelessSingle` and NHibernate still send N
   10-parameter commands.

Against Run 5 `TorporStatelessMultiple`, `TorporStatelessSingle` is `16.31×` slower / `56.38×`
alloc at 1,000 and `22.40×` slower / `63.90×` alloc at 10,000; `NHibernateStatelessBatched` is
`9.49×` slower / `223.77×` alloc at 1,000 and `13.85×` slower / `236.06×` alloc at 10,000.

## 3. Load, change, and write (`StatelessUpdateLoadedBenchmarks`)

All five contenders execute the whole job inside the clock (Run 5, `035085d`): open a session, query
N orders by `OrderNumber` ordered by `id`, annotate `Notes` on every order, and update every row
with a version check in one transaction.

| Method                     | Count | Mean        | Error     | StdDev    | Median      | P50         | P95         | P99         | Ratio | RatioSD | Gen0       | Gen1      | Gen2      | Allocated    | Alloc Ratio |
|--------------------------- |------ |------------:|----------:|----------:|------------:|------------:|------------:|------------:|------:|--------:|-----------:|----------:|----------:|-------------:|------------:|
| **Torpor**                     | **1000**  |    **89.86 ms** |  **1.650 ms** |  **3.018 ms** |    **88.57 ms** |    **88.57 ms** |    **96.62 ms** |    **97.65 ms** |  **1.00** |    **0.05** |          **-** |         **-** |         **-** |   **1744.05 KB** |        **1.00** |
| TorporStatelessSingle      | 1000  |   175.34 ms |  2.711 ms |  2.404 ms |   174.84 ms |   174.84 ms |   178.86 ms |   178.97 ms |  1.95 |    0.07 |          - |         - |         - |   3414.85 KB |        1.96 |
| TorporStatelessMultiple    | 1000  |    10.83 ms |  0.514 ms |  1.337 ms |    10.63 ms |    10.63 ms |    12.96 ms |    16.11 ms |  0.12 |    0.02 |          - |         - |         - |    420.42 KB |        0.24 |
| NHibernateStateless        | 1000  |   194.26 ms |  3.818 ms |  9.293 ms |   193.19 ms |   193.19 ms |   209.78 ms |   214.52 ms |  2.16 |    0.12 |          - |         - |         - |   12727.5 KB |        7.30 |
| NHibernateStatelessBatched | 1000  |   108.10 ms |  2.145 ms |  2.789 ms |   107.08 ms |   107.08 ms |   112.11 ms |   116.49 ms |  1.20 |    0.05 |          - |         - |         - |  14520.27 KB |        8.33 |
|                            |       |             |           |           |             |             |             |             |       |         |            |           |           |              |             |
| **Torpor**                     | **10000** |   **858.69 ms** |  **7.567 ms** |  **7.078 ms** |   **857.95 ms** |   **857.95 ms** |   **870.04 ms** |   **871.25 ms** |  **1.00** |    **0.01** |          **-** |         **-** |         **-** |  **17339.55 KB** |        **1.00** |
| TorporStatelessSingle      | 10000 | 1,811.24 ms | 34.279 ms | 36.678 ms | 1,801.53 ms | 1,801.53 ms | 1,863.49 ms | 1,888.34 ms |  2.11 |    0.04 |  2000.0000 |         - |         - |  34171.94 KB |        1.97 |
| TorporStatelessMultiple    | 10000 |    81.96 ms |  1.632 ms |  1.447 ms |    81.97 ms |    81.97 ms |    84.06 ms |    84.47 ms |  0.10 |    0.00 |          - |         - |         - |   4439.69 KB |        0.26 |
| NHibernateStateless        | 10000 | 1,869.06 ms | 31.572 ms | 29.532 ms | 1,864.34 ms | 1,864.34 ms | 1,920.14 ms | 1,927.11 ms |  2.18 |    0.04 |  7000.0000 | 1000.0000 |         - | 126785.57 KB |        7.31 |
| NHibernateStatelessBatched | 10000 | 1,130.97 ms |  7.449 ms |  6.967 ms | 1,132.35 ms | 1,132.35 ms | 1,140.76 ms | 1,141.46 ms |  1.32 |    0.01 | 10000.0000 | 7000.0000 | 4000.0000 | 136304.08 KB |        7.86 |

- **Before/after `#142` (`TorporStatelessMultiple`, Run 4 `ad296d3` vs Run 5 `035085d`):** before
  `#142`, `TorporStatelessMultiple` ran at `99.01 ms` / `2.67 MB` (`1.11×` time, `1.57×` alloc) at
  1,000 rows and `956.32 ms` / `26.66 MB` (`1.12×` time, `1.57×` alloc, `1000.0000` Gen0) at 10,000
  rows. With `#142`, it drops to **`10.83 ms` / `420.42 KB`** at 1,000 (`9.14×` faster, `6.50×`
  less allocation) and **`81.96 ms` / `4,439.69 KB`** at 10,000 (`11.67×` faster, `6.15×` less
  allocation, saving `22.32 MB`, zero Gen0/Gen1/Gen2).
- **Against `ISession` (`Torpor`) in Run 5:** `TorporStatelessMultiple` is **`8.30×` faster**
  (`0.12×` time) and allocates **`75.9%` less** (`0.24×`, saving `1.29 MB`) at 1,000 rows, and
  **`10.48×` faster** (`0.10×` time) and allocates **`74.4%` less** (`0.26×`, saving `12.60 MB`)
  at 10,000 rows. Because the update phase now takes only one PostgreSQL
  `UPDATE ... FROM unnest(...)` command with pooled slices (section 2), stateless loading's memory
  savings are no longer erased by 10 per-row `NpgsqlParameter`s, and the single statement
  eliminates N per-row plan/executor steps on PostgreSQL.
- **`TorporStatelessSingle`** is `1.95×`–`2.11×` slower than `Torpor` (`16.19×` slower than
  `TorporStatelessMultiple` at 1,000 and `22.10×` slower at 10,000) and allocates `1.96×`–`1.97×`
  the baseline (`8.12×` and `7.70×` `TorporStatelessMultiple`). **`NHibernateStatelessBatched`** is
  `1.20×`–`1.32×` slower than `Torpor` (`9.98×` and `13.80×` slower than `TorporStatelessMultiple`)
  and allocates `34.54×` and `30.70×` what `TorporStatelessMultiple` allocates (`14,520.27 KB` vs
  `420.42 KB`; `136,304.08 KB` vs `4,439.69 KB`).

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
- **Bulk updating existing rows (PostgreSQL with arrays enabled):** use
  `IStatelessSession.UpdateMultiple` / `UpdateMultipleAsync` when entities do not need change
  tracking or dirty-column-only writes. After `#142` (`unnest`), even when loading, modifying 1
  field, and updating 1,000–10,000 rows end-to-end, `TorporStatelessMultiple` was **`8.30×`–`10.48×`
  faster** (`0.12×`–`0.10×` time) and allocated **`75.9%`–`74.4%` less** (`0.24×`–`0.26×`) than
  `ISession` (`10.83 ms` / `420.42 KB` at 1,000; `81.96 ms` / `4,439.69 KB` at 10,000, zero
  Gen0/Gen1/Gen2). Keep `ISession` for interactive units of work, dirty-column-only updates, or
  entities excluded from column-array updates (which fall back to batched `UPDATE`s).
- **Large read-only queries and exports:** use a **DTO projection** (`CreateSQLQuery` or `[Sql]`
  with `AliasToBean`) when a subset of columns suffices (`0.53×` time and `0.20×` allocation at
  1,000 rows — noting that here `Dto` read **4 columns against 9** for the entity contenders); use
  **`IStatelessSession`** when full entities without identity or lazy collections are needed (`0.78×`
  time, `0.69×` allocation at 1,000 rows; only one 1,000-row listing was measured, not multi-page
  reads); use **`ISession` with `SetReadOnly(true)`** when identity or lazy associations are still
  needed (`0.85×`–`0.89×` time, `0.90×` allocation at 1,000 rows).
- **Never write with single stateless calls in a loop:** in these single-sandbox runs, calling
  `Insert` or `Update` one by one in a transaction was **`3.21×`–`3.48×` slower** on insert and
  **`16.19×`–`22.40×` slower** on update than `TorporStatelessMultiple` (`16.31×` and `22.40×` on
  write-only update, `16.19×` and `22.10×` on load-change-write) and allocated far more. Always
  batch with `InsertMultiple` or `UpdateMultiple` (`Delete` and `DeleteMultiple` were not measured
  here).

## Reproduce

Run each class on a `large` cloud sandbox against `postgres:17-alpine`:

```bash
scripts/run-benchmarks-cloud.sh --size large -- --filter '*StatelessInsertBenchmarks*'
scripts/run-benchmarks-cloud.sh --size large -- --filter '*StatelessUpdateBenchmarks*'
scripts/run-benchmarks-cloud.sh --size large -- --filter '*StatelessUpdateLoadedBenchmarks*'
scripts/run-benchmarks-cloud.sh --size large -- --filter '*StatelessListBenchmarks*' '*ReadOnlyListBenchmarks*'
```
