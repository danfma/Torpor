# Benchmark 0021: generated `jsonb` criteria navigation and indexed queries (#106)

Issue #106 implemented generated nested typed `jsonb` criteria descriptors on `<Entity>Columns`
([ADR-0037](../adr/0037-jsonb-criteria-queries.md)) over a plain `NpgsqlSlimDataSourceBuilder`
with neither `EnableDynamicJson()` nor `EnableArrays()`.

Written on 2026-12-22. **Development notes, not a public claim.**

**Read this first.**

- Navigating generated static nested descriptors (`Payload.Customer.Tier`, `Payload.Attempts`,
  `Payload.Tags`) ran in **0.43 ns** (`P50 0.43 ns`) with **0 B allocated**.
- On 2,000 seeded rows (`20` matching rows for selective queries), B-tree expression-indexed
  scalar queries (`ScalarTierEq`: **205.7 μs P50**, `ScalarAttemptsRange`: **223.4 μs P50**)
  were ~**3.1× to 3.5× faster** than `GIN jsonb_ops` containment (`ContainsJsonProbe`:
  **696.9 μs P50**, `ContainsProbe`: **715.0 μs P50**).
- `Contains(probe)` added only **+80 B** and **+22.9 μs** mean over raw `ContainsJson(...)` for
  source-generated `JsonTypeInfo<T>` serialization.
- `HasKeyRoot` (`? 'customer'`) matched and hydrated all **2,000** rows in **2.103 ms P50**
  (`2,087,729 B`, ~`1,044 B`/row including document deserialization).

## Machine and method

| Item | Value |
|---|---|
| Machine | Cloud sandbox `torpor-bench-20261222-000026-74253-5008`, `large` (8 vCPU, 15 GiB), AMD EPYC 2.65GHz, Debian GNU/Linux 13 (trixie) |
| PostgreSQL | `postgres:17-alpine`, Docker limits 2 CPUs / 2 GiB |
| .NET | SDK 11.0.100, runtime 10.0.16 (X64 RyuJIT x86-64-v3, Concurrent Workstation GC); BenchmarkDotNet 0.15.8 `MemoryDiagnoser` |
| Commit | `f521c10` (`feat/106-jsonb-criteria-generator`) |
| Dataset | `2,000` rows in `jsonb_criteria_bench` with `GIN (payload jsonb_ops)`, `((payload->'customer'->>'tier'))`, and `(((payload->>'attempts')::integer))` |

Command:

```bash
scripts/run-benchmarks-cloud.sh --size large -- --filter '*JsonbCriteria*'
```

## Results

| Method | Rows returned | Mean | Error | P50 | P95 | P99 | Allocated |
|---|---:|---:|---:|---:|---:|---:|---:|
| NavigateStaticDescriptors | — | 0.4288 ns | 0.0127 ns | 0.4257 ns | 0.4449 ns | 0.45 ns | 0 B |
| ScalarTierEq | 20 | 207.4 μs | 3.89 μs | 205.7 μs | 223.1 μs | 225.6 μs | 26,304 B |
| ScalarAttemptsRange | 20 | 220.5 μs | 4.32 μs | 223.4 μs | 229.9 μs | 230.5 μs | 25,329 B |
| ContainsJsonProbe | 20 | 691.6 μs | 13.39 μs | 696.9 μs | 709.6 μs | 718.6 μs | 26,256 B |
| ContainsProbe | 20 | 714.4 μs | 8.67 μs | 715.0 μs | 725.9 μs | 726.7 μs | 26,336 B |
| HasKeyRoot | 2,000 | 2,098.1 μs | 23.30 μs | 2,102.8 μs | 2,116.6 μs | 2,120.8 μs | 2,087,729 B |

`ScalarAttemptsRange` showed a mild multimodal distribution (`mValue = 3`), likely reflecting
Docker scheduler/PostgreSQL variance across the 2 CPU container budget; `NavigateStaticDescriptors`
had 2 outliers removed (`1.95 ns`, `1.96 ns`), `HasKeyRoot` had 2 outliers removed (`3` detected),
and `ScalarTierEq` had 3 outliers removed.

## Notes

- Zero-allocation static descriptor navigation is also pinned continuously in
  `tests/Torpor.Allocations.Tests/JsonbCriteriaAllocationTests.cs`.
- All five database benchmarks ran via `IStatelessSession.Query<JsonbCriteriaBenchRow>()` on a
  plain `NpgsqlSlimDataSourceBuilder` with no dynamic JSON or array extensions enabled.
- The benchmark sandbox `torpor-bench-20261222-000026-74253-5008` was removed after artifact
  collection (verified with `sbx --cloud ls`).
