# Benchmark 0020: jsonb clean-flush and dirty-check allocations (#97)

Issue #97 asked to stop allocating a new serialized string for every `jsonb` document on every
clean flush and `IsDirty()` check while keeping ADR-0027 Decision 6 intact (mutable in-place
document edits still detected, reverted edits clean, deterministic serializer output, zero mapping
DSL change, pure `JsonbDocuments`).

Written on 2026-12-21. **Development notes, not a public claim.**

**Read this first.**

- Pure in-memory dirty checking (`IsDirtyWithJsonb` and `CleanFlushWithJsonb`) dropped from
  **808 B per entity to 0 B (−100%)** and got **11.7% to 15.3% faster** across `Count = 1, 10,
  100`.
- `LoadAndCleanFlushWithJsonb` dropped **1,200 B per entity** at `N=1, 10` (`−11.8%`, `−22.2%`) and
  **~1,193 B per entity** at `N=100` (`−23.7%`): `808 B` removed from `Changes` plus `392 B` saved
  per `Capture` (`index = 0..9`) or `384 B` (`index = 10..99`) by storing exact-sized UTF-8
  `byte[]` instead of UTF-16 `string`.
- `LoadMutateAndFlushWithJsonb` dropped **~1,600 B per entity** (`−12.8%` at `N=1`, `−20.9%` at
  `N=10`, `−21.4%` at `N=100`), with wall-clock time dominated by PostgreSQL `UPDATE` round trips
  (within noise: `−3.4%` to `+1.3%`).
- Controls without `jsonb` and with SQL `NULL` `jsonb` had **0 B allocation change** across every
  `Count`.
- Allocation pins in `tests/Torpor.Allocations.Tests/JsonbFlushAllocationTests.cs` enforce `0 B`
  on clean `Flush()`, clean `IsDirty()`, and dirty-detected `IsDirty()` on both `net10.0` and
  `net11.0`.

## Machine and method

| Item | Value |
|---|---|
| Machine | Cloud sandbox `torpor-bench-20261221-163845-14126-3725`, `large` (8 vCPU, 15 GiB), AMD EPYC 2.65GHz, Debian GNU/Linux 13 (trixie) |
| PostgreSQL | `postgres:17-alpine` (17.12 x86_64), Docker limits 2 CPUs / 2 GiB |
| .NET | SDK 11.0.100, runtime 10.0.16 (X64 RyuJIT x86-64-v3, Workstation GC); BenchmarkDotNet 0.15.8 `MemoryDiagnoser` |
| Base | `77fbad7` (`main` `c2fba4b` plus `JsonbFlushBenchmarks` baseline only) |
| Head | `9b06f37` (UTF-8 `JsonbSnapshot` + pooled re-entrancy-safe `[ThreadStatic]` scratch writer) |
| Rounds | 3 interleaved rounds (`base, head`, `head, base`, `base, head`), fresh PostgreSQL container per run |

Command:

```bash
scripts/run-benchmarks-cloud.sh --compare 77fbad7 --rounds 3 --size large \
  -- --filter '*JsonbFlushBenchmarks*'
```

## Results (3-round medians)

### Time (P50)

| Benchmark | N | Unit | Base r1 | Base r2 | Base r3 | Head r1 | Head r2 | Head r3 | Base med | Head med | Delta |
|---|---:|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| LoadAndCleanFlushWithoutJsonb | 1 | μs | 148.4 | 125.1 | 130.2 | 145.5 | 140.8 | 127.0 | 130.2 | 140.8 | +8.15% |
| LoadAndCleanFlushWithNullJsonb | 1 | μs | 168.0 | 153.8 | 149.3 | 156.4 | 158.7 | 154.2 | 153.8 | 156.4 | +1.72% |
| LoadAndCleanFlushWithJsonb | 1 | μs | 182.6 | 166.1 | 167.6 | 169.5 | 173.9 | 173.2 | 167.6 | 173.2 | +3.36% |
| IsDirtyWithJsonb | 1 | ns | 611.3 | 698.9 | 623.7 | 542.0 | 541.5 | 547.1 | 623.7 | 542.0 | -13.10% |
| CleanFlushWithJsonb | 1 | ns | 649.5 | 635.6 | 648.0 | 562.7 | 578.0 | 567.2 | 648.0 | 567.2 | -12.46% |
| LoadMutateAndFlushWithJsonb | 1 | μs | 418.5 | 386.1 | 410.4 | 396.4 | 380.4 | 399.8 | 410.4 | 396.4 | -3.40% |
| LoadAndCleanFlushWithoutJsonb | 10 | μs | 157.7 | 144.4 | 152.0 | 148.9 | 147.7 | 141.8 | 152.0 | 147.7 | -2.83% |
| LoadAndCleanFlushWithNullJsonb | 10 | μs | 188.1 | 171.2 | 172.7 | 177.4 | 171.1 | 174.1 | 172.7 | 174.1 | +0.80% |
| LoadAndCleanFlushWithJsonb | 10 | μs | 256.5 | 245.1 | 242.3 | 237.4 | 252.9 | 243.8 | 245.1 | 243.8 | -0.50% |
| IsDirtyWithJsonb | 10 | μs | 6.208 | 6.054 | 6.249 | 5.257 | 5.220 | 5.340 | 6.208 | 5.257 | -15.33% |
| CleanFlushWithJsonb | 10 | μs | 6.086 | 6.134 | 6.137 | 5.229 | 5.255 | 5.204 | 6.134 | 5.229 | -14.76% |
| LoadMutateAndFlushWithJsonb | 10 | ms | 1.363 | 1.325 | 1.368 | 1.373 | 1.348 | 1.353 | 1.363 | 1.353 | -0.68% |
| LoadAndCleanFlushWithoutJsonb | 100 | μs | 329.6 | 317.4 | 324.9 | 315.3 | 317.5 | 328.9 | 324.9 | 317.5 | -2.28% |
| LoadAndCleanFlushWithNullJsonb | 100 | μs | 352.0 | 342.6 | 355.2 | 338.3 | 336.9 | 332.9 | 352.0 | 336.9 | -4.30% |
| LoadAndCleanFlushWithJsonb | 100 | μs | 760.5 | 762.4 | 775.6 | 757.8 | 744.6 | 744.7 | 762.4 | 744.7 | -2.33% |
| IsDirtyWithJsonb | 100 | μs | 60.21 | 60.49 | 58.99 | 53.17 | 53.03 | 54.15 | 60.21 | 53.17 | -11.69% |
| CleanFlushWithJsonb | 100 | μs | 58.23 | 60.50 | 58.93 | 51.68 | 52.57 | 51.73 | 58.93 | 51.73 | -12.21% |
| LoadMutateAndFlushWithJsonb | 100 | ms | 9.175 | 9.131 | 9.200 | 9.347 | 9.248 | 9.297 | 9.175 | 9.297 | +1.33% |

### Allocation (median bytes per operation)

| Benchmark | N | Base med | Head med | Delta |
|---|---:|---:|---:|---:|
| LoadAndCleanFlushWithoutJsonb | 1 | 5,608 B | 5,608 B | +0.00% |
| LoadAndCleanFlushWithNullJsonb | 1 | 5,832 B | 5,832 B | +0.00% |
| LoadAndCleanFlushWithJsonb | 1 | 10,168 B | 8,968 B | -11.80% |
| IsDirtyWithJsonb | 1 | 808 B | 0 B | -100.00% |
| CleanFlushWithJsonb | 1 | 808 B | 0 B | -100.00% |
| LoadMutateAndFlushWithJsonb | 1 | 12,536 B | 10,936 B | -12.76% |
| LoadAndCleanFlushWithoutJsonb | 10 | 10,368 B | 10,368 B | +0.00% |
| LoadAndCleanFlushWithNullJsonb | 10 | 10,776 B | 10,776 B | +0.00% |
| LoadAndCleanFlushWithJsonb | 10 | 54,137 B | 42,137 B | -22.17% |
| IsDirtyWithJsonb | 10 | 8,080 B | 0 B | -100.00% |
| CleanFlushWithJsonb | 10 | 8,080 B | 0 B | -100.00% |
| LoadMutateAndFlushWithJsonb | 10 | 80,497 B | 63,681 B | -20.89% |
| LoadAndCleanFlushWithoutJsonb | 100 | 66,145 B | 66,145 B | +0.00% |
| LoadAndCleanFlushWithNullJsonb | 100 | 68,889 B | 68,889 B | +0.00% |
| LoadAndCleanFlushWithJsonb | 100 | 503,216 B | 383,935 B | -23.70% |
| IsDirtyWithJsonb | 100 | 80,800 B | 0 B | -100.00% |
| CleanFlushWithJsonb | 100 | 80,800 B | 0 B | -100.00% |
| LoadMutateAndFlushWithJsonb | 100 | 750,238 B | 589,476 B | -21.43% |

## Accounting

The seeded `BenchDocument` JSON size is `392 B` for `index = 0..9` (`"Document 0"`) and `393 B`
for `index = 10..99` (`"Document 10"`) at `revision = 1`:

- Base UTF-16 `string` snapshot/check at `revision = 1`: `(22 + 2 * 392 + 7) & ~7 = 808 B` and
  `(22 + 2 * 393 + 7) & ~7 = 808 B`.
- Head UTF-8 `byte[]` snapshot at `revision = 1`: `(24 + 392 + 7) & ~7 = 416 B` (`−392 B`) for
  `index = 0..9`, and `(24 + 393 + 7) & ~7 = 424 B` (`−384 B`) for `index = 10..99`.
- Head dirty check (`Matches` / `MatchesOrNull`): `0 B` (`−808 B` at `revision = 1`, `−816 B` once
  `revision >= 10` pushes `index = 10..99` to `394 B` or `revision >= 100` pushes `index = 0..9`
  to `394 B`).
- `LoadAndCleanFlushWithJsonb` savings: `1,200 B` at `N=1`, `12,000 B` at `N=10`, and
  `10 * 1,200 + 90 * 1,192 = 119,280 B` theoretical (`119,281 B` measured) at `N=100`.
- `LoadMutateAndFlushWithJsonb` savings (in steady state after warmup/pilot, loaded and mutated
  rows have `revision >= 100`, giving `392 B` initial capture + `816 B` check + `392 B`
  recapture = `1,600 B` per entity): `1,600 B` measured at `N=1`; `16,816 B` measured at `N=10`
  (`10 * 1,600 + 816`, because `Session.ProfileOf` calls `HasNext()` on entity 1 when `N > 1`,
  running one extra `Changes` check); `160,762 B` measured at `N=100` (`160,816 B` theoretical,
  within 54 B BDN rounding over 64 operations).

## Design note

See [ADR-0027](../adr/0027-jsonb-columns.md) Decision 6 for the `JsonbSnapshot` contract,
re-entrancy-safe `[ThreadStatic]` scratch writer (`64 KiB` retention cap), writer-option matching,
and why `JsonbDocuments` stays pure rather than caching bytes across `Changes`, `BindUpdate`, and
`Capture`.
