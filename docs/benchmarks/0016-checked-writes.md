# Benchmark 0016: what checking every update and delete costs (ADR-0019, Decision 6)

ADR-0019 makes every `UPDATE` and `DELETE` of a flush check its affected rows. On an owned session in
autocommit with `WriteBatching.Atomic`, a flush of two or more writes that holds an update or a delete
now goes through the implicit transaction (begin, batch, commit) where an unversioned one used to be
one atomic batch. This note measures that on the benchmarks the ADR names.

Written on 2026-12-08. **Development notes, not a public claim.** The local numbers below are too noisy to
read; the cloud comparison at the end of this note (one sandbox, both sides, three of its four runs) is the
measurement.

## Machine and method

| Item | Value |
|---|---|
| Machine | Apple M1 Pro, macOS 26 (Darwin 25.6), shared with other work (another agent's builds ran on it; the load was not measured) |
| PostgreSQL | `postgres:17-alpine` in Docker Desktop, 2 CPUs and 2 GiB, a fresh container per run (`scripts/run-benchmarks.sh`) |
| .NET | 10.0.15, Arm64 RyuJIT, JIT only; BenchmarkDotNet 0.15.8 `MemoryDiagnoser` |
| Job | `--job short`: ShortRun, 3 iterations, 1 launch, 3 warmups: one run per side, as the task allowed |
| Sides | base `9fae5d7` (`main`), head `71224f5` (slice 1), each in its own worktree, base first, run once |
| Command | `scripts/run-benchmarks.sh --filter '*UnversionedUpdateMany*' '*UnversionedLoadModifyFlush*' '*InsertMany*' --job short` |

With 3 iterations per row the time columns carry almost no information (the error columns are as large as
the means in several rows); allocation is exact.

## Allocation (exact, per operation)

| Benchmark (Torpor row) | Base | Head | Difference |
|---|---|---|---|
| InsertMany, 10 orders | 33.75 KB | 33.75 KB | 0 |
| InsertMany, 100 orders | 294.66 KB | 294.56 KB | -0.10 KB |
| UnversionedLoadModifyFlush (one update) | 5.08 KB | 5.18 KB | +0.10 KB |
| UnversionedUpdateMany, 10 tags | 23.83 KB | 24.35 KB | +0.52 KB |
| UnversionedUpdateMany, 100 tags | 205.78 KB | 206.18 KB | +0.40 KB |

The insert-only flushes do not change (they stay one atomic batch). The update flushes allocate 0.4 to 0.5 KB more
per flush, which is the implicit transaction's objects (one per flush, not per entity). The load-modify-flush row
moves by 0.10 KB with a single write, which should not have changed: it is reported as measured and not explained.

## Time (mean, StdDev, P50 of 3 iterations; a spread this wide is not a measurement)

| Benchmark (Torpor row) | Base | Head |
|---|---|---|
| InsertMany, 10 | 905.4 us (StdDev 81 us), P50 871.3 us | 758.2 us (StdDev 29 us), P50 744.8 us |
| InsertMany, 100 | 3,037.8 us (StdDev 131 us), P50 3,077.0 us | 5,378.4 us (StdDev 2,777 us), P50 4,303.1 us |
| UnversionedLoadModifyFlush | 874.6 us (StdDev 94 us), P50 825.4 us | 865.0 us (StdDev 1.4 us), P50 865.5 us |
| UnversionedUpdateMany, 10 | 6.677 ms (StdDev 1.88 ms), P50 7.144 ms | 4.616 ms (StdDev 0.02 ms), P50 4.612 ms |
| UnversionedUpdateMany, 100 | 49.371 ms (StdDev 14.66 ms), P50 44.000 ms | 37.221 ms (StdDev 0.32 ms), P50 37.154 ms |

The unversioned update rows are faster on head, and the insert-only row at 100 is slower on head with a StdDev of
2.8 ms: both are inside the machine's noise (the same code, the insert path, moved by 77% between sides), so
**no cost and no speed-up is claimed**. The earlier measurement of the implicit transaction (note 0009: +51 us at 10
updates, nothing measurable at 100) was the only evidence of the cost until the cloud comparison below.

## Cloud comparison (one sandbox, base and head on the same machine)

`scripts/run-benchmarks-cloud.sh --compare main --rounds 2 -- --filter '*UpdateMany*' '*InsertMany*' --launchCount 3`,
on 2026-12-08, base `9fae5d7` (main) against head `7c76e98`. Sandbox: 4 vCPUs, 8 GB, Debian 13 under Docker
29.10.1, PostgreSQL in a container on the same machine. The plan was base, head, head, base. **The second base
run did not finish:** the local command watching the sandbox reached its two-hour limit and the script removed
the sandbox; the three finished runs were copied out before that. So there is one base run and two head runs, and
the drift between the first and the last run, which the second base run was there to show, is not measured.

P50 of the `Torpor` row (BenchmarkDotNet, `--launchCount 3`), and the allocation per operation:

| Benchmark | Base | Head, run 1 | Head, run 2 | Head against base (P50) | Allocated, base → head |
|---|---|---|---|---|---|
| UnversionedUpdateMany, 10 | 2.310 ms | 2.308 ms | 2.298 ms | −0.1%, −0.5% | 23.91 KB → 24.38 KB |
| UnversionedUpdateMany, 100 | 20.092 ms | 19.878 ms | 19.694 ms | −1.1%, −2.0% | 205.75 KB → 206.21 KB |
| UpdateMany (versioned), 10 | 2.607 ms | 2.636 ms | 2.662 ms | +1.1%, +2.1% | 37.51 KB → 37.80 KB, 37.57 KB |
| UpdateMany (versioned), 100 | 23.231 ms | 23.862 ms | 24.155 ms | +2.7%, +4.0% | 332.38 KB → 332.14 KB, 332.40 KB |
| InsertMany, 10 | 629.8 us | 654.8 us | 665.1 us | +4.0%, +5.6% | 33.19 KB → 33.08 KB, 33.22 KB |
| InsertMany, 100 | 3,562.5 us | 3,732.4 us | 3,610.8 us | +4.8%, +1.4% | 293.69 KB → 293.84 KB, 293.72 KB |

What this shows, and what it does not:

- **The path the rule changes, an unversioned flush of updates, costs nothing measurable in time** (within
  ±2% at both sizes, head not slower in either run) and **about 0.47 KB more per flush**, the same at 10 and at
  100 writes, so it is a fixed cost of the flush and not a cost per write.
- **Versioned updates and inserts read 1% to 6% slower on head at P50.** One base run cannot tell that from
  drift: the two head runs differ from each other by up to 3.4% (InsertMany, 100), and the StdDev of a single
  run is 3% for UpdateMany at 100 and 20% for InsertMany at 10. Their allocations did not change. **No cost is
  claimed and none is ruled out** for these two; a regression of a few percent there would come from the
  implementation (the cascade pass and the owner links), not from the affected-rows rule, which versioned writes
  already followed.
- To settle it: the same command with only `--filter '*UpdateMany*'`, so the four runs fit in the two hours a
  watched run has.
