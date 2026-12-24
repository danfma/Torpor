# Benchmark 0026: a full column map cache (ADR-0042, slice 2)

The column map cache of a result shape holds 64 command texts and never evicts. A query composed
from `SqlFragment` parts can produce more texts than that from one call site, and from then on every
new text resolves its header on each execution. This note measures what that costs.

Measured on 2026-12-24. **Development notes, not a public claim.**

## The rule, fixed before the end-to-end rounds

The cost shows if, for a query that returns one row, end to end, the full cache is

- (a) slower by 2% or more, with the verdict "slower", or
- (b) allocating 10% or more extra bytes per operation.

One shape is enough. If it shows, the cache is changed; if not, nothing under `src/` changes. The
coordinator of the task chose both numbers. ADR-0042 does not set them. The rule reads the default
configuration (Npgsql's automatic preparation off).

**Verdict per row:** "slower" or "faster" when the difference of the median P50 is larger than the
control's and every round has the same sign; otherwise "not distinguishable".

## Machine and method

| Item | Value |
|---|---|
| Machine | Cloud VM, 4 vCPU (Arm Neoverse-V2), Debian GNU/Linux 13 (trixie) |
| .NET | SDK 11.0.100, runtime 10.0.16 (Arm64 RyuJIT) |
| PostgreSQL | 17.12 (`postgres:17-alpine`) in Docker 29.10.2, `--cpus 2 --memory 2g`, pinned to CPU 2 |
| Client | `taskset -c 0,1`, connected to the container's address (no `docker-proxy` in the path) |
| Npgsql | 11.0.0. Automatic preparation off (`Max Auto Prepare=0`, the default), except where a table says on (`Max Auto Prepare=200`, `Auto Prepare Min Usages=5`) |

**PostgreSQL runs beside the client, so there is almost no network latency. The share of any client
cost in an operation is therefore the largest it can be.** Over a real network it is smaller.

The harness is `benchmarks/Torpor.Benchmarks/Queries/ColumnMaps`. Nothing under `src/` differs from
`main` except in the benchmark-only build named below.

- **One operation:** open a session, compose the `WHERE` with `SqlFragment.Where` over seven
  optional filters, `CreateSQLQuery`, `ORDER BY id LIMIT` 1 or 100, and `ListAsync`. Every filter is
  true for every row, so the filters do not change the rows returned.
- **Shapes:** an entity of 5 columns, an entity of 25, and a DTO projection of 5 (`AliasToBean`).
- **One run** is one process: 6,000 warm-up operations, a pause, 1,000 more, then 20,000 measured.
  P50 is over the single operations. Bytes are `GC.GetTotalAllocatedBytes` over the measured loop,
  divided by the operations.
- **Side A, "cached":** 63 other texts ran first, then the measured one (mask `0b0101010`). The cache
  holds 64 texts, the measured one among them.
- **Side B, "full":** 64 other texts ran first. The cache holds 64 texts and never the measured one.
- **Proof of the state:** each run reads the cache's `Count` and takes the column map of every one of
  the 128 texts before and after the measured loop. Taking a cached map allocates 0 B and resolving a
  header does not, so this tells which texts are cached. A full cache adds nothing when it is asked.
- **Mix:** each operation draws its filters from a fixed pseudo-random sequence, the same on every
  run. Side A is a build with `MaxEntries = 1024`, which holds all 128 texts; side B is the normal
  build, which holds the first 64 it saw.
- **Control:** side A built a second time from the same commit, in its own worktree (the mix: the
  1024 build, twice).
- **Rounds:** 8. Each round runs every case, its three builds together, in the order A, B, control in
  rounds 1, 4, 5 and 8 and the reverse in rounds 2, 3, 6 and 7 (ABBA).
- Nothing else was started on the machine during the rounds: no build server and no code map build.
  The agent that drove the run stayed idle, and its editor processes stayed resident.

## Taking the column map, isolated

`ColumnMapCacheBenchmarks` (BenchmarkDotNet 0.15.8, 3 launches, `MemoryDiagnoser`, client on CPUs 0 and 1):
`For` against an `NpgsqlDataReader` with the shape's real header, on a full cache.

| Shape | Columns | Hit P50 | Miss P50 | Miss − hit | Hit bytes | Miss bytes |
|---|---:|---:|---:|---:|---:|---:|
| narrow | 5 | 93 ns | 153 ns | +60 ns | 0 B | 144 B |
| wide | 25 | 258 ns | 1069 ns | +811 ns | 0 B | 384 B |
| projection | 5 | 91 ns | 157 ns | +66 ns | 0 B | 176 B |

<!-- tables -->

## Results after 4 of 8 rounds

### One text, preparation off: A cached, B full

| Shape | Rows | P50 A | P50 B | B − A | Per round | Control − A | Control per round | Bytes A | Bytes B | Extra bytes | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---:|---|
| narrow | 1 | 85.4 µs | 85.3 µs | -0.14% | -1.0 to +0.5% | +1.00% | +0.3 to +2.1% | 7,114 | 7,262 | +148 (+2.1%) | not distinguishable |
| wide | 1 | 121.0 µs | 121.5 µs | +0.41% | -1.7 to +2.3% | +0.48% | -1.5 to +2.2% | 9,941 | 10,321 | +380 (+3.8%) | not distinguishable |
| projection | 1 | 85.7 µs | 86.6 µs | +1.02% | -0.1 to +3.8% | +2.09% | -1.9 to +6.4% | 5,052 | 5,279 | +227 (+4.5%) | not distinguishable |
| narrow | 100 | 157.2 µs | 157.3 µs | +0.05% | -0.2 to +1.2% | +0.12% | -0.1 to +5.0% | 43,466 | 43,609 | +144 (+0.3%) | not distinguishable |
| wide | 100 | 308.2 µs | 311.4 µs | +1.04% | -5.1 to +2.1% | -0.52% | -3.5 to -0.1% | 110,683 | 111,067 | +384 (+0.3%) | not distinguishable |
| projection | 100 | 153.0 µs | 162.6 µs | +6.29% | -0.4 to +14.0% | +0.58% | -0.5 to +3.4% | 18,224 | 18,400 | +176 (+1.0%) | not distinguishable |

### The mix of 128 texts, preparation off: A holds all, B holds 64

| Shape | Rows | P50 A | P50 B | B − A | Per round | Control − A | Control per round | Bytes A | Bytes B | Extra bytes | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---:|---|
| narrow | 1 | 91.2 µs | 90.3 µs | -0.96% | -4.5 to +2.8% | -3.11% | -7.1 to +2.0% | 7,500 | 7,580 | +79 (+1.1%) | not distinguishable |
| wide | 1 | 152.9 µs | 153.7 µs | +0.55% | +0.2 to +1.8% | -0.23% | -0.6 to +2.3% | 10,315 | 10,510 | +195 (+1.9%) | slower |
| projection | 1 | 99.7 µs | 97.8 µs | -1.98% | -2.8 to +0.0% | +0.00% | -4.2 to +3.5% | 5,429 | 5,521 | +92 (+1.7%) | not distinguishable |
| narrow | 100 | 151.4 µs | 163.0 µs | +7.67% | -0.9 to +15.6% | +7.50% | -4.6 to +21.4% | 43,850 | 43,923 | +73 (+0.2%) | not distinguishable |
| wide | 100 | 334.8 µs | 343.1 µs | +2.47% | +0.0 to +8.0% | -0.89% | -4.4 to +11.6% | 111,065 | 111,257 | +192 (+0.2%) | slower |
| projection | 100 | 173.9 µs | 173.8 µs | -0.06% | -1.8 to +0.9% | -7.15% | -15.9 to +1.5% | 18,605 | 18,694 | +88 (+0.5%) | not distinguishable |

### One text, one row, preparation on: A cached, B full

| Shape | Rows | P50 A | P50 B | B − A | Per round | Control − A | Control per round | Bytes A | Bytes B | Extra bytes | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---:|---|
| narrow | 1 | 64.6 µs | 64.4 µs | -0.33% | -7.0 to +7.9% | +2.56% | -3.8 to +10.4% | 7,017 | 7,163 | +147 (+2.1%) | not distinguishable |
| wide | 1 | 68.5 µs | 63.1 µs | -7.93% | -17.4 to +3.2% | +12.43% | -17.5 to +25.5% | 8,962 | 9,340 | +378 (+4.2%) | not distinguishable |
| projection | 1 | 62.8 µs | 65.4 µs | +4.20% | -14.6 to +10.7% | +3.60% | -4.4 to +14.6% | 5,080 | 5,183 | +104 (+2.0%) | not distinguishable |

In the mix, 49.7 to 49.7% of side B's measured operations had a cached text; sides A and control had every one cached. Every run passed the state check.

<!-- end tables -->
