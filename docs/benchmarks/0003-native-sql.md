# Benchmark 0003: native SQL scalars and commands

Phase 4, slice C, of `plans/query-apis-sql-and-ast.md` (ADR-0006, Decisions 3, 9 and 12):
`ISQLQuery.UniqueResult<T>` and `ExecuteUpdate` against the same raw SQL run by Dapper, Dapper.AOT,
EF Core and NHibernate, in the same run. Measured on 2026-12-05 and 2026-12-06. **Development notes, not a public
claim.**

## What is measured

Two end-to-end classes in `benchmarks/Torpor.Benchmarks/EndToEnd`, each operation in a fresh
session, context or connection, as `GetByIdBenchmarks` does. The host verifies every store's result
before any benchmark process starts (`StoreVerification.VerifyNativeSqlAsync`).

| Class | Statement | Torpor | Dapper, Dapper.AOT | EF Core | NHibernate |
|---|---|---|---|---|---|
| `UniqueResultBenchmarks` | `SELECT version FROM orders WHERE id = $1` (the seeded read row) | `CreateSQLQuery($"…{id.Value}").UniqueResultAsync<int>()` | `QuerySingleAsync<int>` | `Database.SqlQuery<int>($"… AS \"Value\" …").SingleAsync()`, which EF wraps in a `LIMIT 2` subquery | `CreateSQLQuery(…).SetGuid(…).UniqueResultAsync<int>()`, stateless session |
| `ExecuteUpdateBenchmarks` | `UPDATE orders SET notes = $1 WHERE id = $2` (the written row) | `CreateSQLQuery($"…").ExecuteUpdateAsync()` | `ExecuteAsync` | `Database.ExecuteSqlAsync($"…")` | `CreateSQLQuery(…).ExecuteUpdateAsync()`, stateless session |

- Torpor's session is clean, so under `FlushMode.Auto` the statement runs alone in autocommit: the
  flush policy scans the (empty) tracked entities and begins no transaction (ADR-0006,
  Decision 9). NHibernate runs in a stateless session, as its other read paths here do; a stateful
  one would add its own flush checks.
- Every contender binds the identifier as a `uuid` parameter. Torpor interpolates `{id.Value}`, the
  raw `Guid`, as the others pass `id.Value`; so its hole takes the value conversions' miss path
  (one array read, then `Add<Guid>`) and calls no converter. Binding `{id}`, the `OrderId` value
  object, would add one virtual call to its converter. EF Core is the runtime-built model
  (raw SQL does not use the compiled model).

## Runs

- **Command (JIT):** `scripts/run-benchmarks-cloud.sh -- --filter '*UniqueResultBenchmarks*'
  '*ExecuteUpdateBenchmarks*' --launchCount 3`, at `e637f3b` (the benchmarked code is `003fa87`;
  `e637f3b` only adds documentation). Sandbox `torpor-bench-20261206-130533-77569-22438`. It ran
  before the review moved the execution sequence into `QueryRun`; a guarded local short run of
  both commits measured the same Torpor allocations within 0.01 KB (`UniqueResult` 2.82 against
  2.81 KB, `ExecuteUpdate` 2.99 against 2.98 KB), and the JIT tables were not rerun.
- **Command (Native AOT):** the same filter narrowed to `.Torpor` and `.DapperAot` (the only
  contenders that run as Native AOT), plus `--runtimes nativeaot10.0`, rerun alone at `5588f9b`.
  Sandbox `torpor-bench-20261206-142604-95616-28602`. A first run at `003fa87`
  (`torpor-bench-20261206-025129-61205-32489`) shared its window with an interrupted JIT sandbox
  and is withdrawn.
- **Machine:** medium sandboxes, 4 vCPU / 8 GiB, AMD EPYC 2.65 GHz, Debian 13, linux/amd64; .NET
  10.0.15, SDK 11.0.100, BenchmarkDotNet 0.15.8; PostgreSQL 17 in Docker (`--cpus 2 --memory 2g`).
- **Concurrency.** Both published runs ran alone. Each run is one
  sandbox, so the rows of a table compare within a run, not across the two tables.
- One run each. Run-to-run noise was not measured for these classes; benchmark 0002 measured up to
  3 to 5 points of ratio between sandboxes for identical code.

## Results

### `UniqueResult<int>`, JIT x64 (P50 / mean, allocated)

| Contender | P50 | Mean | StdDev | Allocated | Ratio (mean) |
|---|---:|---:|---:|---:|---:|
| **Torpor** | 178.7 µs | 179.7 µs | 6.6 µs | 2.63 KB | 1.00 |
| Dapper | 175.9 µs | 176.9 µs | 9.5 µs | 2.54 KB | 0.99 |
| Dapper.AOT | 170.0 µs | 171.9 µs | 6.8 µs | 2.63 KB | 0.96 |
| EF Core | 228.7 µs | 229.0 µs | 13.7 µs | 10.94 KB | 1.28 |
| NHibernate | 212.6 µs | 212.3 µs | 11.0 µs | 26.42 KB | 1.18 |

### `UniqueResult<int>`, Native AOT x64

Rerun alone at `5588f9b` (after the review fixes), sandbox
`torpor-bench-20261206-142604-95616-28602`. It replaces a first run that shared its window with an
interrupted JIT sandbox and is withdrawn.

| Contender | P50 | Mean | StdDev | Allocated | Ratio (mean) |
|---|---:|---:|---:|---:|---:|
| **Torpor** | 184.8 µs | 184.9 µs | 9.9 µs | 2.85 KB | 1.00 |
| Dapper.AOT | 194.3 µs | 194.7 µs | 8.7 µs | 2.86 KB | 1.06 |

### `ExecuteUpdate`, JIT x64

| Contender | P50 | Mean | StdDev | Allocated | Ratio (mean) |
|---|---:|---:|---:|---:|---:|
| **Torpor** | 274.1 µs | 349.1 µs | 114.6 µs | 2.89 KB | 1.00 (RatioSD 0.52) |
| Dapper | 278.3 µs | 344.7 µs | 113.0 µs | 2.87 KB | 1.10 |
| Dapper.AOT | 228.3 µs | 237.2 µs | 22.7 µs | 2.73 KB | 0.76 |
| EF Core | 243.9 µs | 274.8 µs | 79.1 µs | 3.48 KB | 0.88 |
| NHibernate | 261.1 µs | 291.0 µs | 78.5 µs | 15.55 KB | 0.93 |

### `ExecuteUpdate`, Native AOT x64

Same run as above.

| Contender | P50 | Mean | StdDev | Allocated | Ratio (mean) |
|---|---:|---:|---:|---:|---:|
| **Torpor** | 431.3 µs | 386.5 µs | 97.7 µs | 3.09 KB | 1.00 (RatioSD 0.43) |
| Dapper.AOT | 351.9 µs | 359.8 µs | 81.0 µs | 2.96 KB | 1.01 |

## Reading

- **`UniqueResult<int>` under JIT is level with Dapper, and 5% slower than Dapper.AOT.** In the
  same run on the same sandbox, Torpor's P50 is 1.6% above Dapper's (178.7 against 175.9 µs) and
  5.1% above Dapper.AOT's (170.0 µs), with standard deviations of 6.6 and 6.8 µs. The gap to
  Dapper.AOT is a real within-run difference, not noise from another sandbox; its cause is not
  isolated here (candidates: the session open and dispose, and the flush policy's scan, which
  Dapper.AOT does not have). Torpor allocates 0.09 KB more than Dapper (2.63 against 2.54 KB) and
  the same as Dapper.AOT. EF Core allocates 4.2 times as much and NHibernate 10 times. Under Native
  AOT, in one clean run, Torpor's P50 is 4.9% below Dapper.AOT's (184.8 against 194.3 µs, standard
  deviations 9.9 and 8.7 µs), with the same allocations (2.85 against 2.86 KB). One run only: this
  is a within-run result, not a claim that Torpor is faster.
- **`ExecuteUpdate` is not conclusive.** Under JIT, four of the five contenders (Torpor, Dapper,
  EF Core, NHibernate) have standard deviations of 78 to 115 µs on means of 275 to 349 µs, and
  medians well below their means, which points at a multimodal distribution; Dapper.AOT is the
  exception (22.7 µs on 237.2 µs). The ordering then depends on which mode each launch landed in.
  The common cost is a write that waits on the server (a WAL flush in a 2-CPU container).
  Allocations are stable and comparable: Torpor 2.89 KB against Dapper's 2.87 KB. The clean Native
  AOT run is bimodal for both contenders too (standard deviations 98 and 81 µs), so it settles
  nothing about time either; it allocates 3.09 against 2.96 KB. Before any claim
  about time, `ExecuteUpdate` needs more launches, or a server configured to make the write latency
  stable (`synchronous_commit = off` for the benchmark database), measured for every contender.
- **What Torpor's numbers include.** The session open and dispose, the flush policy's scan of an
  empty session, the handler (pooled text buffer, generic binding through the value conversions)
  and the single-use query object. A clean session adds no transaction and no extra round trip.

## The implicit transaction's round trips (ADR-0006, Decision 9)

Measured on 2026-12-05 with a TCP proxy that counted the client's write bursts (one per round
trip) between Npgsql 11.0.0 and PostgreSQL 17, sync and async (a throwaway probe, not committed):

| Call | Round trips | Bursts |
|---|---:|---|
| auto-flush of one insert, then `UniqueResult` (implicit transaction) | 3 | `BEGIN`+`INSERT` \| `SELECT` \| `COMMIT` |
| auto-flush of one insert, then `ExecuteUpdate` (implicit transaction) | 3 | `BEGIN`+`INSERT` \| `UPDATE` \| `COMMIT` |
| explicit `Flush()` (autocommit), then `UniqueResult` | 2 | `INSERT` \| `SELECT` |
| clean session, `UniqueResult` | 1 | `SELECT` |

Npgsql sends `BEGIN` in the same write as the first statement (`NpgsqlTransaction.Init` only
prepends it), and `COMMIT` is its own round trip. So option (iii) costs exactly one round trip more
than an unwrapped flush, and only when writes are pending.

## Local JIT gate: get by id must not regress

- Run on 2026-12-06 on the owner's Apple M1 Pro: `scripts/run-benchmarks.sh --filter
  '*GetByIdBenchmarks.Torpor' '*IdentityMapHit*Torpor*'`, `main` at `6352cbd` against the branch
  at `e637f3b`, each from its own worktree, in four interleaved rounds (odd rounds `main` first,
  even rounds the branch first).
- Before each run the script waited for no other benchmark, no `run-benchmarks-cloud.sh` alive and
  a 1-minute load below 4. Every run started below 4 (3.01 to 3.96) and none overlapped a cloud
  run: the first round started 24 s after the JIT cloud run ended, and the script logged no cloud
  run at any round's end. No round was discarded or redone. Loads at the end of each run (3.93 to
  6.10) are the benchmark's own.
- Rule (plan, Phase 3 Verification Plan, amended 2026-12-05): the branch's median of rounds not
  above `main`'s, for time; allocations within `main`'s range.

| Round | Start load (`main`, branch) | `main` get by id | branch get by id | `main` hit, sync / async | branch hit, sync / async |
|---|---|---:|---:|---:|---:|
| 1 | 3.01, 3.77 | 348.8 µs, 3.89 KB | 328.2 µs, 4.05 KB | 10.87 / 11.87 ns | 10.43 / 11.72 ns |
| 2 | 3.57, 3.05 | 331.1 µs, 4.04 KB | 328.2 µs, 4.05 KB | 10.85 / 11.81 ns | 10.52 / 11.66 ns |
| 3 | 3.66, 3.57 | 322.4 µs, 4.04 KB | 324.5 µs, 4.05 KB | 10.60 / 11.66 ns | 10.49 / 11.81 ns |
| 4 | 3.96, 3.93 | 330.2 µs, 4.04 KB | 323.1 µs, 4.05 KB | 10.64 / 12.58 ns | 10.48 / 11.76 ns |

(Means; the identity-map hits allocate nothing on either side.)

- **Time passes.** Get by id: median 326.4 µs on the branch against 330.7 µs on `main`. Identity-map
  hit: 10.49 against 10.75 ns (sync) and 11.74 against 11.84 ns (async).
- **Allocations: 0.01 KB above `main`'s range.** Get by id allocates 4.05 KB on the branch in every
  round, against 3.89 to 4.04 KB on `main`. Cause: the benchmark opens a session per operation, and
  `Session` gained reference fields in this slice, which cross the rounding from 4.04 to 4.05 KB.
  Nothing per query or per row changed on the get-by-id path.
  - After the review (`caba967`) `Session` reads the value conversions through its trackers'
    catalog, so only `_flushPolicy` remains: 8 B per session on 64-bit. A guarded local short rerun
    (load 3.38 and 3.60) still measured 4.05 KB on the branch against 4.04 KB on `main`.
  - **Accepted** (coordinator, 2026-12-06): 4.05 KB is within `main`'s own earlier measured values
    (benchmark 0002's gate recorded 4.05 KB on `main`), and the cost is per session, not per query
    or row. The plan's Phase 4 Verification Plan records the decision.
