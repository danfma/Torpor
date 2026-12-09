# Benchmark 0017: the clean flush with the owner guard (ADR-0024)

Written on 2026-12-09. **Development notes, not a public claim.**

ADR-0024 adds a guard phase to the flush and a per-owner record to the cascade pass. This note
measures what a flush with nothing to write pays for it, against `7fbec32` (`main` before the ADR),
with the benchmarks that exist for that path.

## Method

| Item | Value |
|---|---|
| Machine | the developer's Mac (Apple Silicon, arm64), shared, not a cloud sandbox: `sbx` was not used, so treat the intervals as indicative |
| PostgreSQL | `postgres:17-alpine`, 2 CPUs, 2 GiB, a fresh container per run (`scripts/run-benchmarks.sh`) |
| .NET | runtime 10.0.15, Arm64 RyuJIT, BenchmarkDotNet `MemoryDiagnoser` |
| Run | `--filter '*CascadePassBenchmarks.Flush' '*InitializedBagFlushBenchmarks*' --launchCount 1 --maxIterationCount 20`, three rounds, base and head interleaved (base, head, base, head, base, head); the base is a detached worktree of `7fbec32`; `benchmarks/` is byte-identical on both sides |

## Result

Mean of the three launches, plus or minus the standard deviation of the three; allocation is 0 B on
both sides in every row.

| Benchmark | Case | base mean ns (launches) | head mean ns (launches) | delta | 
|---|---|---|---|---|
| CascadePass.Flush | Count=1 | 49.7 +/- 0.4 (50.0, 49.8, 49.3) | 51.9 +/- 0.4 (52.2, 51.4, 52.0) | +4.3% |
| CascadePass.Flush | Count=100 | 1375.0 +/- 2.2 (1377.3, 1373.1, 1374.5) | 1465.5 +/- 21.5 (1473.0, 1441.2, 1482.2) | +6.6% |
| CascadePass.Flush | Count=1000 | 16939.7 +/- 211.8 (17087.5, 16697.1, 17034.4) | 17605.2 +/- 488.7 (17277.0, 17371.8, 18166.9) | +3.9% |
| InitializedBag.Flush | Count=1,Members=10 | 156.2 +/- 3.3 (154.8, 153.8, 159.9) | 171.9 +/- 5.9 (177.8, 166.0, 171.8) | +10.1% |
| InitializedBag.Flush | Count=1,Members=100 | 703.3 +/- 8.0 (712.2, 696.8, 700.9) | 734.8 +/- 25.1 (723.4, 717.4, 763.5) | +4.5% |
| InitializedBag.Flush | Count=100,Members=10 | 9643.4 +/- 427.9 (9440.1, 9355.1, 10135.1) | 9634.0 +/- 102.1 (9523.0, 9724.0, 9654.9) | -0.1% |
| InitializedBag.Flush | Count=100,Members=100 | 65858.3 +/- 57.9 (65797.5, 65864.5, 65912.9) | 67083.5 +/- 273.7 (67220.6, 66768.4, 67261.6) | +1.9% |
| InitializedBag.Flush | Count=1000,Members=10 | 93704.5 +/- 387.0 (93797.3, 94036.6, 93279.5) | 95693.5 +/- 545.5 (96180.7, 95104.1, 95795.7) | +2.1% |
| InitializedBag.Flush | Count=1000,Members=100 | 763456.4 +/- 31346.2 (782564.6, 780524.5, 727280.1) | 772440.7 +/- 26965.2 (751824.1, 762541.7, 802956.4) | +1.2% |

## Reading

- A clean flush pays 2 to 3 ns more at one order and about 1 ns per versioned owner with collections
  (the record around each visit and one check of the due flag): the CascadePass rows move by +2% to
  +7%. The InitializedBag rows move by +0% to +10%, the largest at one owner, where the fixed cost
  is a larger share; at 100 and 1000 owners the rows are within about 2% (the noise of this machine is
  of that order: see the intervals).
- A first version walked the guard phase on every flush and measured +9% to +10% at one order; the
  pass now tells the flush whether any guard is due, and a flush with none starts after the guard
  step (`PendingWriteCursor` with `guards: false`).
- This is a regression of a few nanoseconds per flush, reported and not blocking
  (ADR-0024, Decision 7). It does not include the cost of an owner that does have a guard: one
  `UPDATE` of one row, by design.
