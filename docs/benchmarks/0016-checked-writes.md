# Benchmark 0016: what checking every update and delete costs (ADR-0019, Decision 6)

ADR-0019 makes every `UPDATE` and `DELETE` of a flush check its affected rows. On an owned session in
autocommit with `WriteBatching.Atomic`, a flush of two or more writes that holds an update or a delete
now goes through the implicit transaction (begin, batch, commit) where an unversioned one used to be
one atomic batch. This note measures that on the benchmarks the ADR names.

Written on 2026-12-08. **Development notes, not a public claim. The cloud comparison the ADR asks for
(`scripts/run-benchmarks-cloud.sh --compare main --rounds 3 ... --launchCount 3`) is pending: it needs the
cloud sandbox script, which this session could not run.**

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
updates, nothing measurable at 100) is the only evidence of the cost; the cloud comparison is what will settle it.
