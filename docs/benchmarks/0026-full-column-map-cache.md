# Benchmark 0026: a full column map cache (ADR-0042, slice 2)

The column map cache of a result shape holds 64 command texts and never evicts. A query composed
from `SqlFragment` parts can produce more texts than that from one call site, and from then on every
new text resolves its header on each execution. This note measures what that costs.

Measured on 2026-12-24. **Development notes, not a public claim.**

## Result: the cost does not show

The cache is left as it is. No behaviour under `src/` changed; only a comment was corrected.

- **(a) Time:** no one-row row is "slower". With one text, the largest difference in favour of the
  cached side was +2.18% (projection, preparation off): B was slower in 6 of the 8 rounds and the
  control moved +1.16%, so the verdict is "not distinguishable". In the mix it was +3.54%, with the
  control at +10.99%.
- **(b) Bytes:** a one-row query on a full cache allocates at most 5.5% more per operation
  (preparation off; 4.2% with it on), below the 10% of the rule.
- **The end-to-end timing is too noisy to see a 2% effect.** The control, two builds of the same code,
  differed by more than 2% in 62 of the 120 round pairs (-20.3 to +26.9%). Some whole runs were about
  a quarter slower than the others. So (a) alone would not rule out a small cost.
- **The isolated figure estimates it, well below the 2%.** Resolving a header adds 60 to 811 ns. As a share of the cached
  side's P50 for a one-row query, that is 0.07 to 0.66% with preparation off and 0.08 to 1.18% with it
  on, the most for the entity of 25 columns. This comparison is not part of the rule; it is why the
  noise does not leave the question open. It comes from a hot loop, so it is an estimate, not an upper
  bound: the projection's extra bytes are 176 isolated and 278 end to end, and the cause was not looked
  for.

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
| PostgreSQL | 17.12 (`postgres:17-alpine`) in Docker 29.10.2, `--memory 2g`, pinned to one CPU (CPU 2) |
| Client | `taskset -c 0,1`, connected to the container's address (no `docker-proxy` in the path) |
| Npgsql | 11.0.0. Automatic preparation off (`Max Auto Prepare=0`, the default), except where a table says on (`Max Auto Prepare=200`, `Auto Prepare Min Usages=5`) |

**PostgreSQL runs beside the client, so there is almost no network latency. The share of any client
cost in an operation is therefore the largest it can be.** Over a real network it is smaller.

The harness is `benchmarks/Torpor.Benchmarks/Queries/ColumnMaps`. Nothing under `src/` differs from
`main` in behaviour, except in the benchmark-only build named below.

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
  The agent that drove the run stayed idle, and its editor processes stayed resident. The run
  script committed and pushed the tables after every second round, between two runs.

## Taking the column map, isolated

`ColumnMapCacheBenchmarks` (BenchmarkDotNet 0.15.8, 3 launches, `MemoryDiagnoser`, client on CPUs 0 and 1):
`For` against an `NpgsqlDataReader` with the shape's real header, on a full cache.

| Shape | Columns | Hit P50 | Miss P50 | Miss − hit | Hit bytes | Miss bytes |
|---|---:|---:|---:|---:|---:|---:|
| narrow | 5 | 93 ns | 153 ns | +60 ns | 0 B | 144 B |
| wide | 25 | 258 ns | 1069 ns | +811 ns | 0 B | 384 B |
| projection | 5 | 91 ns | 157 ns | +66 ns | 0 B | 176 B |

After review the harness was refactored and this benchmark run again: the same bytes, and every P50
within 4 ns of the table. Each of the 45 end-to-end cases was also run once: all passed the state
check, and the bytes per operation were within 3.1% of the median of the rounds. Time was not measured
again end to end, since the measured operation did not change.

<!-- tables -->

## Results after 8 of 8 rounds

### One text, preparation off: A cached, B full

| Shape | Rows | P50 A | P50 B | B − A | Per round | Control − A | Control per round | Bytes A | Bytes B | Extra bytes | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---:|---|
| narrow | 1 | 86.0 µs | 85.3 µs | -0.83% | -20.9 to +0.5% | +0.27% | -20.3 to +2.1% | 7,120 | 7,260 | +140 (+2.0%) | not distinguishable |
| wide | 1 | 122.1 µs | 121.9 µs | -0.10% | -13.6 to +2.3% | -0.82% | -15.7 to +2.2% | 9,937 | 10,321 | +384 (+3.9%) | not distinguishable |
| projection | 1 | 85.7 µs | 87.6 µs | +2.18% | -0.1 to +16.3% | +1.16% | -1.9 to +20.4% | 5,056 | 5,334 | +278 (+5.5%) | not distinguishable |
| narrow | 100 | 157.2 µs | 157.6 µs | +0.24% | -14.9 to +1.2% | +0.36% | -13.8 to +18.2% | 43,466 | 43,609 | +144 (+0.3%) | not distinguishable |
| wide | 100 | 308.8 µs | 309.8 µs | +0.35% | -11.4 to +4.6% | +1.27% | -3.5 to +6.3% | 110,683 | 111,067 | +384 (+0.3%) | not distinguishable |
| projection | 100 | 153.0 µs | 153.7 µs | +0.46% | -11.3 to +14.0% | -0.25% | -12.9 to +3.4% | 18,224 | 18,400 | +176 (+1.0%) | not distinguishable |

### The mix of 128 texts, preparation off: A holds all, B holds 64

| Shape | Rows | P50 A | P50 B | B − A | Per round | Control − A | Control per round | Bytes A | Bytes B | Extra bytes | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---:|---|
| narrow | 1 | 89.7 µs | 90.7 µs | +1.13% | -4.5 to +25.4% | -0.59% | -16.3 to +24.3% | 7,498 | 7,570 | +72 (+1.0%) | not distinguishable |
| wide | 1 | 150.1 µs | 144.4 µs | -3.82% | -8.5 to +1.8% | -3.58% | -16.0 to +2.3% | 10,315 | 10,509 | +193 (+1.9%) | not distinguishable |
| projection | 1 | 90.1 µs | 93.3 µs | +3.54% | -2.8 to +11.3% | +10.99% | -4.2 to +26.9% | 5,440 | 5,525 | +85 (+1.6%) | not distinguishable |
| narrow | 100 | 149.5 µs | 150.7 µs | +0.84% | -0.9 to +15.6% | +7.12% | -4.6 to +24.7% | 43,850 | 43,922 | +73 (+0.2%) | not distinguishable |
| wide | 100 | 333.8 µs | 330.8 µs | -0.91% | -1.9 to +8.0% | +0.27% | -4.4 to +11.6% | 111,065 | 111,258 | +192 (+0.2%) | not distinguishable |
| projection | 100 | 168.8 µs | 164.4 µs | -2.63% | -5.1 to +0.9% | -12.69% | -15.9 to +1.5% | 18,605 | 18,694 | +89 (+0.5%) | not distinguishable |

### One text, one row, preparation on: A cached, B full

| Shape | Rows | P50 A | P50 B | B − A | Per round | Control − A | Control per round | Bytes A | Bytes B | Extra bytes | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---:|---|
| narrow | 1 | 71.5 µs | 70.2 µs | -1.72% | -10.1 to +13.0% | +1.01% | -9.8 to +15.0% | 7,017 | 7,164 | +147 (+2.1%) | not distinguishable |
| wide | 1 | 68.6 µs | 64.2 µs | -6.31% | -17.4 to +7.0% | +5.50% | -17.5 to +25.5% | 8,964 | 9,340 | +377 (+4.2%) | not distinguishable |
| projection | 1 | 63.7 µs | 64.9 µs | +1.91% | -17.9 to +10.7% | +2.86% | -4.4 to +14.6% | 5,076 | 5,183 | +107 (+2.1%) | not distinguishable |

In the mix, 49.7% of side B's measured operations had a cached text; sides A and control had every one cached. Every run passed the state check, which the run script made then
and the harness makes now.

<!-- end tables -->

Two figures do not match the isolated 176 B. The one-row projection allocates 278 B more on a full
cache with preparation off and 107 B more with it on (with 100 rows and preparation off it is 176 B).
Its bytes move between runs of one build (preparation off: side A 5,034 to 5,225 B, side B 5,216 to
5,432 B); the cause was not looked for. The first of the two is the 5.5% of (b).

## What this does not measure

- Many sessions at once. A miss on a full cache takes no lock and writes nothing shared, but no
  concurrent run was made.
- A network between the client and PostgreSQL, which would make the share smaller.
- A projection of more than 5 members.
- Entities of more than 25 columns. The resolver compares each column with each result name, so a
  miss grows faster than the number of columns.
- .NET 11, x64 and Native AOT.

## Run it again

```bash
# PostgreSQL in TORPOR_BENCH_PG. Side A of the mix is a build with
# ColumnMapCache.MaxEntries = 1024 (src/Torpor/Sql/ColumnMapCache.cs), not committed.
dotnet run --project benchmarks/Torpor.Benchmarks -c Release -- --filter '*ColumnMapCacheBenchmarks*' --launchCount 3
dotnet <Torpor.Benchmarks.dll> column-map-cache setup
dotnet <Torpor.Benchmarks.dll> column-map-cache <narrow|wide|projection> <rows> <hit|full|mix> <off|on>
```

One `column-map-cache` run prints one line: shape, rows, side, preparation, P50 µs, mean µs, bytes per
operation, `Count` before and after, cached texts of the 128 before and after, and the share of
measured operations whose text was cached. The script that ordered the runs and built the tables is
not in the repository.
