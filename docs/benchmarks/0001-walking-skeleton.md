# Benchmark 0001: walking skeleton on PostgreSQL

Phase 3, Slice 6. Torpor's first end-to-end numbers against EF Core, Dapper, Dapper.AOT and
NHibernate, plus microbenchmarks of the generated read path and the session internals, and a
start-up and footprint comparison. Measured on 2026-12-03.

**Read this first.**

- Every end-to-end operation is dominated by the database round trip through Docker Desktop's VM
  (a whole get by id takes about 325 µs). On get-by-id and N-by-id, all six libraries land within
  about 8% of each other.
- The one large end-to-end difference is a Torpor **loss**: a load-modify-flush costs 233 to 275 µs
  (30 to 37%) more than EF Core or Dapper. Torpor's flush wraps its single `UPDATE` in a
  transaction and pays one extra round trip for the `COMMIT`; in one invocation, Dapper sending the
  same statements takes 1,063.0 µs against Torpor's 1,062.1 µs (plain Dapper: 774.6 µs). Since
  fixed: a single-statement flush now skips the transaction (see "After: single-statement flush").
- Allocations: Torpor allocates far less than EF Core JIT and NHibernate (2.4 to 9 times), but only
  1.11 times less than EF Core compiled on get-by-id, and **5 to 15% more than Dapper** in 3 of 4 scenarios
  (get-by-id, load-modify-flush, unchanged flush).
- The in-memory unit of work (identity-map hit, clean flush) is 3 to 29 times cheaper than EF Core's
  and NHibernate's, with 0 B allocated.
- Start-up: the win is Native AOT against EF Core on ReadyToRun (about 30 ms against 280 ms, 14 MiB
  against 125 MiB). Against Dapper.AOT, also Native AOT, Torpor **trails** by 3.5 to 5.8 ms at P50 and
  3.1 to 7.4 ms at P95 (three runs; 7.4 ms in the run tabled below).

## Environment

| | |
|---|---|
| Host | Apple M1 Pro, 10 cores (8 performance, 2 efficiency), 16 GB, macOS 26.7.3 (Tahoe, 25G342) |
| .NET | SDK 11.0.100; benchmarks run on .NET 10.0.15 (Arm64 RyuJIT), Native AOT with ILCompiler 10.0 |
| BenchmarkDotNet | 0.15.8, `MemoryDiagnoser`, default job, `--launchCount 3` |
| PostgreSQL | 17.11 (`postgres:17-alpine`, aarch64 musl), one container for every library |
| Container limits | `--cpus 2 --memory 2g`; data on the container's own file system |
| Docker | Docker Desktop, server 29.9.2; its Linux VM has 6 CPUs and 3.8 GiB |
| Driver | Npgsql 11.0.0 for every library (one shared, pinned version) |
| Libraries | EF Core 10.0.15 with Npgsql.EntityFrameworkCore.PostgreSQL 10.0.4; Dapper 2.1.100; Dapper.AOT 1.1.0; NHibernate 5.7.1 |

Docker on macOS runs Linux containers in a VM. Every query crosses the host loopback, the VM's
network bridge and back, so the absolute round-trip times here are higher, and noisier, than on
Linux or against a database on a real network. Compare libraries within a table, not with numbers
from other machines.

EF Core 11.0.0 and its Npgsql provider target `net11.0` only, so EF Core stays on the latest 10.0.x
to run on `net10.0` like everything else.

## Method

- **Same data, same entity, same database.** `scripts/run-benchmarks.sh` starts one container,
  creates the schema from the sample's DDL (`OrderingSchema`), copies 1,000 orders in with binary
  `COPY` and runs `VACUUM ANALYZE`. Every library maps the same `Ordering.Domain.Order` (a sealed
  entity with a strong id, value objects and a `Money` component) to the same table. Dapper and
  Dapper.AOT rebuild the domain object through `[UnsafeAccessor]`, as Torpor does.
- **Checked once, before measuring.** The host verifies that every library reads the same order,
  and, with a statement-level trigger that counts `UPDATE`s, that each one sends exactly one
  `UPDATE` for a change and none for an unchanged entity. It also reads the notes back with plain
  SQL: a change must store the new value, and an unchanged flush must leave it. All
  six libraries, and the control below, pass. The trigger is removed before seeding, so a killed
  run cannot leave it on the measured table.
- **One library per process.** BenchmarkDotNet runs every benchmark in its own process, and each
  process opens only the store of the library it measures (target-specific setup), so the Torpor
  and Dapper.AOT scenarios also run under Native AOT. The JIT tables below were measured before
  this setup change; it changes no measured call (the earlier setup opened all six stores, but each
  process still measured one of them).
- **Public API, with one white-box exception.** Every end-to-end and unit-of-work benchmark
  registers through the public `OrderingMappings.AddTo` and uses `ISession`. `Ordering.Persistence`
  grants `InternalsVisibleTo` to the benchmark project only so the hydration microbenchmark can call
  the generated `OrderPersistence.Hydrate` directly, to measure generated code.
- **Idiomatic use.** Reads use no tracking where the library has the choice (EF Core
  `AsNoTracking`, NHibernate stateless session); a change uses tracking (EF Core change tracker,
  NHibernate session plus transaction). Torpor has no no-tracking mode yet, so its reads always
  track. Dapper has no unit of work: its "modify" is a hand-written `UPDATE` of the one column.
- **Fresh unit of work per operation.** Each operation opens a session or context and a pooled
  connection, and disposes them. EF Core uses `PooledDbContextFactory`.
- **EF Core configurations.** "EfCore" is JIT with a runtime-built model and inline LINQ.
  "EfCoreCompiled" is a **compiled model plus `EF.CompileAsyncQuery`**, not precompiled queries.
  EF Core 10.0.15 cannot precompile queries for this domain: the generator fails on `Order`
  ("Expression must be writeable"), and a minimal probe showed that the code it generates for a
  sealed entity does not compile (CS0030, a cast to `IInjectableService`); it also rejects a
  context passed as a method parameter. The compiled model is generated with `dotnet ef dbcontext
  optimize` (dotnet-ef 10.0.15) and committed, because the build-time task in
  Microsoft.EntityFrameworkCore.Tasks 10.0.15 runs before the assembly reaches `bin/` (a clean
  build fails) and warns on every build.
- **Percentiles.** BenchmarkDotNet computes P50, P95 and P99 over **iteration means** (each
  iteration runs many operations), not over single operations. They show run-to-run stability,
  not tail latency per request. BenchmarkDotNet 0.15.8 has no P99 column; the suite adds one
  with the same percentile estimator.
- **Allocated** is managed memory per operation, inclusive of the driver.

Raw results (Markdown, CSV, HTML and full JSON) are written to `artifacts/benchmarks/` by the run;
they are not committed.

```sh
scripts/run-benchmarks.sh --filter '*' --launchCount 3 --artifacts artifacts/benchmarks/jit
scripts/run-benchmarks.sh --filter '*ParameterBinder*' '*IdentityMapHit*Torpor*' '*CleanFlush*Torpor*' \
  --runtimes nativeaot10.0 --launchCount 3 --artifacts artifacts/benchmarks/nativeaot
scripts/run-benchmarks.sh --filter '*EndToEnd*.Torpor' '*EndToEnd*.DapperAot' \
  --runtimes nativeaot10.0 --artifacts artifacts/benchmarks/nativeaot-e2e
scripts/run-benchmarks.sh --filter '*LoadModifyFlush*.Torpor' '*LoadModifyFlush*.Dapper' \
  '*LoadModifyFlush*.DapperInTransaction' --launchCount 3 --artifacts artifacts/benchmarks/control
scripts/measure-startup.sh
```

## End-to-end results (JIT)

### Get by id (fresh session, one row)

| Library | Mean | P50 | P95 | P99 | Allocated |
|---|---:|---:|---:|---:|---:|
| Torpor | 324.1 µs | 323.9 µs | 329.3 µs | 331.7 µs | 4.04 KB |
| EF Core | 350.4 µs | 353.5 µs | 365.7 µs | 368.5 µs | 9.82 KB |
| EF Core compiled | 342.0 µs | 343.3 µs | 346.6 µs | 348.5 µs | 4.48 KB |
| Dapper | 328.8 µs | 329.8 µs | 339.7 µs | 347.1 µs | 3.68 KB |
| Dapper.AOT | 330.4 µs | 328.7 µs | 341.9 µs | 343.0 µs | 3.80 KB |
| NHibernate | 345.2 µs | 344.0 µs | 357.1 µs | 362.0 µs | 25.77 KB |

### N by id (one session, 10 sequential gets)

| Library | Mean | P50 | P95 | P99 | Allocated |
|---|---:|---:|---:|---:|---:|
| Torpor | 3.215 ms | 3.211 ms | 3.268 ms | 3.29 ms | 21.69 KB |
| EF Core | 3.393 ms | 3.386 ms | 3.496 ms | 3.55 ms | 92.25 KB |
| EF Core compiled | 3.267 ms | 3.263 ms | 3.357 ms | 3.44 ms | 38.75 KB |
| Dapper | 3.252 ms | 3.252 ms | 3.352 ms | 3.44 ms | 25.45 KB |
| Dapper.AOT | 3.256 ms | 3.252 ms | 3.322 ms | 3.34 ms | 25.21 KB |
| NHibernate | 3.341 ms | 3.339 ms | 3.504 ms | 3.58 ms | 190.50 KB |

### Load, modify, flush (one column changes)

| Library | Mean | P50 | P95 | P99 | Allocated |
|---|---:|---:|---:|---:|---:|
| Torpor | 1,011.3 µs | 1,008.6 µs | 1,037.2 µs | 1,043.8 µs | 5.97 KB |
| EF Core | 778.1 µs | 776.8 µs | 834.2 µs | 850.2 µs | 22.13 KB |
| EF Core compiled | 736.4 µs | 733.3 µs | 759.4 µs | 767.2 µs | 17.94 KB |
| Dapper | 763.3 µs | 764.5 µs | 790.8 µs | 798.9 µs | 5.19 KB |
| Dapper.AOT | 762.3 µs | 762.6 µs | 785.7 µs | 789.1 µs | 5.11 KB |
| NHibernate | 1,056.8 µs | 1,055.7 µs | 1,074.5 µs | 1,097.5 µs | 38.60 KB |

### Load and flush an unchanged entity (no `UPDATE`)

| Library | Mean | P50 | P95 | P99 | Allocated |
|---|---:|---:|---:|---:|---:|
| Torpor | 325.9 µs | 325.6 µs | 333.4 µs | 334.9 µs | 4.05 KB |
| EF Core | 358.8 µs | 356.5 µs | 388.1 µs | 394.6 µs | 10.28 KB |
| EF Core compiled | 342.1 µs | 341.1 µs | 356.6 µs | 358.5 µs | 6.02 KB |
| Dapper | 328.3 µs | 327.7 µs | 340.5 µs | 344.8 µs | 3.84 KB |
| Dapper.AOT | 328.6 µs | 326.4 µs | 350.3 µs | 370.6 µs | 3.81 KB |
| NHibernate | 621.9 µs | 623.9 µs | 649.7 µs | 660.0 µs | 29.64 KB |

Dapper has nothing to flush: its row is the load alone.

### What the database saw

A one-off run with `log_statement=all` shows the statements per operation (Npgsql sends a pending
`BEGIN` together with the next command, so it costs no round trip of its own):

| Library | Load-modify-flush | Unchanged flush | Round trips (modify / unchanged) |
|---|---|---|---:|
| Torpor | `SELECT`; `BEGIN` + `UPDATE`; `COMMIT` | `SELECT` | 3 / 1 |
| EF Core (both) | `SELECT`; `UPDATE` | `SELECT` | 2 / 1 |
| Dapper (both) | `SELECT`; `UPDATE` | `SELECT` | 2 / 1 |
| NHibernate | `BEGIN` + `SELECT`; `UPDATE`; `COMMIT` | `BEGIN` + `SELECT`; `COMMIT` | 3 / 2 |

EF Core 7 and later skip the transaction when `SaveChanges` sends a single statement. Torpor always
opens its implicit transaction at the first write.

### Control: Dapper with Torpor's statements

To test whether the `COMMIT` explains Torpor's load-modify-flush gap, one extra benchmark runs
Dapper's load-modify-flush with exactly Torpor's statements: the `SELECT` outside a transaction,
then the `UPDATE` inside an explicit transaction and a `COMMIT`. It is a control, not a library
comparison. The three rows below come from **one invocation** (same container, `--launchCount 3`),
so they compare directly; they differ from the main table above because that ran in another
container.

| Method | Mean | P50 | P95 | P99 | Allocated |
|---|---:|---:|---:|---:|---:|
| Torpor | 1,062.1 µs | 1,059.8 µs | 1,101.0 µs | 1,119.3 µs | 5.97 KB |
| Dapper | 774.6 µs | 774.0 µs | 794.6 µs | 797.2 µs | 5.26 KB |
| Dapper, `UPDATE` in a transaction (control) | 1,063.0 µs | 1,056.6 µs | 1,100.2 µs | 1,103.9 µs | 5.67 KB |

Adding the transaction moves Dapper by 288 µs, onto Torpor's time (ratio 1.00). The transaction's
`COMMIT` round trip explains the whole gap; Torpor's own work on this path costs nothing measurable.
Two other same-run deltas agree on the size of one `COMMIT` round trip: NHibernate's unchanged
flush against its get by id (277 µs, main tables) and Torpor against Dapper.AOT on load-modify-flush
under Native AOT (268 µs).

## End-to-end results (Native AOT, Torpor and Dapper.AOT)

The same four scenarios under Native AOT, for the two libraries that run there. Default job (one
launch, unlike the `--launchCount 3` of the JIT tables), and a fresh container, so compare the two
rows of a table, not these numbers with the JIT tables.

| Scenario | Torpor mean | Torpor P50 / P95 / P99 | Torpor allocated | Dapper.AOT mean | Dapper.AOT P50 / P95 / P99 | Dapper.AOT allocated |
|---|---:|---:|---:|---:|---:|---:|
| Get by id | 365.8 µs | 363.0 / 386.9 / 391.2 µs | 4.15 KB | 368.4 µs | 368.0 / 373.6 / 373.9 µs | 3.93 KB |
| N by id (10) | 3.492 ms | 3.505 / 3.625 / 3.64 ms | 21.79 KB | 3.605 ms | 3.582 / 3.888 / 4.01 ms | 25.34 KB |
| Load, modify, flush | 1,087.2 µs | 1,075.0 / 1,151.5 / 1,185.0 µs | 6.08 KB | 819.4 µs | 810.7 / 891.2 / 920.8 µs | 5.30 KB |
| Unchanged flush | 367.5 µs | 367.4 / 373.0 / 375.0 µs | 4.16 KB | 374.1 µs | 373.5 / 388.8 / 404.4 µs | 3.94 KB |

The picture matches JIT: reads tie, load-modify-flush loses by the same one round trip (268 µs),
and Torpor allocates about 0.1 KB more per operation than under JIT. Both libraries are 8 to 14%
slower than in the JIT tables; with a different container and one launch, that difference is not
attributable to Native AOT.

## Microbenchmarks (development guides)

### Hydration of one row from an in-memory reader (JIT) — not a public claim

No driver and no I/O: an in-memory `DbDataReader` positioned on one row.

| Method | Mean | P50 | P95 | P99 | Allocated |
|---|---:|---:|---:|---:|---:|
| Torpor generated `Hydrate` | 22.20 ns | 21.61 ns | 23.58 ns | 23.68 ns | 104 B |
| Hand-written, typed getters | 13.26 ns | 13.30 ns | 13.43 ns | 13.61 ns | 104 B |
| Hand-written, `GetFieldValue<T>` | 13.85 ns | 13.83 ns | 14.06 ns | 14.42 ns | 104 B |
| Dapper row parser, then the same restoration | 70.14 ns | 69.49 ns | 73.36 ns | 75.64 ns | 320 B |

Torpor allocates exactly what the hand-written code does (the entity), but takes about 9 ns more.
Benchmark 0002 found the cause. The hand-written rows call the getters on the sealed in-memory
reader, and Torpor receives a `DbDataReader`. Hand-written code that builds the order the same way
through `DbDataReader` runs level with Torpor. Reaching `Hydrate` through the session's shared
generic tracker adds 1 to 2 ns per row. Against the real Npgsql reader, Torpor is within 2% of
hand-written code (see `0002-hydration.md`).

### ADR-0004 prototype 8, re-measured

The `ISession`-versus-sealed-`Session` comparison is **skipped**: the owner already kept
`ISession` (ADR-0004), and measuring the sealed class needs `InternalsVisibleTo` into the core,
which the benchmark project does not get. The other two cases run under JIT and Native AOT.

Binder `Add<T>` with a value type. Each operation creates one `NpgsqlParameter<T>` and clears the
collection, so the 200 B (192 B for a NULL) is the driver's parameter, in every row:

| Method | JIT mean | JIT P99 | Native AOT mean | Native AOT P99 | Allocated |
|---|---:|---:|---:|---:|---:|
| `Add<int>` on the sealed `NpgsqlParameterBinder` | 23.57 ns | 26.75 ns | 29.66 ns | 30.81 ns | 200 B |
| `Add<int>` through `IParameterBinder` | 25.41 ns | 26.18 ns | 32.03 ns | 32.59 ns | 200 B |
| Hand-written `NpgsqlParameter<int>` | 22.54 ns | 22.75 ns | 27.69 ns | 28.73 ns | 200 B |
| `AddNull<int>` on the sealed binder | 23.44 ns | 23.67 ns | 34.63 ns | 39.25 ns | 192 B |
| `AddNull<int>` through `IParameterBinder` | 25.42 ns | 25.62 ns | 37.05 ns | 41.90 ns | 192 B |

The interface costs about 2 ns per parameter (1.8 to 2.4 ns, JIT and Native AOT alike), more than
the spike's ~0.6 ns, which used a different binder and no driver parameter; the sealed binder adds
1 to 2 ns over hand-written code.

Identity-map hit (`Get` of an entity the session already holds; the lookup goes through the
generic `EntitySlot` index) and a flush of one clean tracked entity:

| Method | JIT mean | JIT P99 | Native AOT mean | Native AOT P99 | Allocated |
|---|---:|---:|---:|---:|---:|
| Torpor `ISession.Get` hit | 10.86 ns | 11.28 ns | 18.14 ns | 18.36 ns | 0 B |
| Torpor `ISession.GetAsync` hit (completes synchronously) | 11.92 ns | 12.01 ns | 19.07 ns | 20.07 ns | 0 B |
| EF Core `Find` hit (JIT only) | 31.09 ns | 31.62 ns | n/a | n/a | 64 B |
| NHibernate `Get` hit (JIT only) | 162.75 ns | 169.00 ns | n/a | n/a | 216 B |
| Torpor `Flush`, one clean entity | 16.65 ns | 17.57 ns | 26.41 ns | 26.87 ns | 0 B |
| EF Core `SaveChanges`, one clean entity (JIT only) | 475.64 ns | 491.75 ns | n/a | n/a | 824 B |
| NHibernate `Flush`, one clean entity (JIT only) | 395.49 ns | 434.83 ns | n/a | n/a | 1,176 B |

The spike measured ~16.9 ns for an `ISession.Get` hit under Native AOT; the real session takes
18.1 ns. EF Core and NHibernate cannot run under Native AOT, so their rows are JIT only.

## Start-up and footprint

`scripts/measure-startup.sh`: three console apps (`benchmarks/Startup`) that each open a
connection and read one order by id, as separate processes (not BenchmarkDotNet). One untimed
priming launch per variant, then 20 launches per variant, interleaved, so each timed launch is a
new process with a warm OS file cache. Time to first query runs from process launch to the end of
the first query, connection open included. RSS is the peak from `/usr/bin/time -l`. Same container
limits as above. All three publishes had 0 IL/AOT warnings.

| Variant | First query P50 | First query P95 | Peak RSS P50 | Peak RSS P95 | Size |
|---|---:|---:|---:|---:|---:|
| Torpor, Native AOT | 30.7 ms | 36.1 ms | 14.1 MiB | 14.1 MiB | 4.9 MiB (executable) |
| Dapper.AOT, Native AOT | 26.7 ms | 28.7 ms | 14.0 MiB | 14.0 MiB | 5.0 MiB (executable) |
| EF Core, ReadyToRun (JIT) | 280.3 ms | 295.1 ms | 124.9 MiB | 125.0 MiB | 21.4 MiB (publish folder, without the shared runtime) |

Two more runs, before and after changes to the script that do not touch the timed launches, gave
first-query P50 / P95 of Torpor 29.2 / 32.9, Dapper.AOT 25.7 / 29.8 and EF Core 272.7 / 288.5 ms
(earlier), and Torpor 34.1 / 40.8, Dapper.AOT 28.3 / 34.4 and EF Core 315.4 / 450.6 ms (later, on a
busier host), with the same RSS and sizes.

EF Core is **not** Native AOT here: Native AOT needs precompiled queries, which EF Core 10.0.15
cannot generate for this sealed entity (see Method). It runs framework-dependent with ReadyToRun,
the best JIT start-up it offers, with the compiled model and `EF.CompileAsyncQuery`.

## Analysis

- **Reads are a tie, decided by the round trip.** Get by id, N by id and the unchanged flush put
  every library up to about 10% from Torpor, except NHibernate's unchanged flush (91% slower: its
  transaction adds a `COMMIT` round trip). Torpor is the fastest mean in all three, but its lead
  over Dapper (about 1%) is inside the run-to-run spread. The honest claim is "no read overhead over
  Dapper", not "faster than Dapper".
- **Load-modify-flush is a Torpor loss, and the cause is known.** Torpor's implicit transaction
  adds a `COMMIT` round trip (statement log above). In one invocation, Dapper with Torpor's
  statements moves from 774.6 to 1,063.0 µs, level with Torpor's 1,062.1 µs (control above). Other
  same-run deltas give the same size for one `COMMIT` round trip: NHibernate's unchanged flush, whose
  only extra statement is a `COMMIT`, costs 277 µs more than its get by id (621.9 against 345.2 µs),
  and under Native AOT Torpor trails Dapper.AOT by 268 µs.
  NHibernate pays the same `COMMIT` on load-modify-flush and lands next to Torpor. Skipping the implicit
  transaction when a flush sends a single statement (as EF Core does) keeps "all-or-nothing", since
  one statement is atomic on its own; that is a change to an owner decision, so it is a follow-up,
  not part of this slice. With several statements, the transaction stays.
- **Allocations: a clear win against the ORMs, not against Dapper.** Torpor allocates 2.4 to 4.3
  times less than EF Core JIT, 1.11 (get-by-id) to 3 times less than EF Core compiled, and 6 to 9
  times less than NHibernate. Against Dapper it allocates 5 to 15% more in 3 of 4 scenarios
  (get-by-id +10%, load-modify-flush +15%, unchanged flush +5%) and 15% less only on N by id,
  while Torpor tracks every read and Dapper tracks nothing.
- **The unit of work is cheap.** An identity-map hit and a clean flush cost 11 to 17 ns with 0 B
  under JIT, versus 31 ns and 476 ns for EF Core, and 163 ns and 395 ns for NHibernate. These
  matter for sessions that hold many entities; they are invisible next to a 325 µs get by id.
- **Native AOT is slower than JIT on the microbenchmarks** (18.1 versus 10.9 ns for a hit, 26.4
  versus 16.7 ns for a clean flush, 5 to 12 ns more per parameter). Expected: the JIT has tiered PGO and
  guarded devirtualization, Native AOT does not. Torpor's case for Native AOT is start-up and
  footprint, not steady-state speed.
- **Start-up: the win is Native AOT, not Torpor.** Torpor and Dapper.AOT reach their first query in
  26 to 34 ms with 14 MiB RSS and a 5 MiB executable; EF Core on ReadyToRun needs 273 to 315 ms and
  125 MiB. Against Dapper.AOT, Torpor trails by 3.5 to 5.8 ms at P50 and 3.1 to 7.4 ms at P95 across three
  runs (7.4 ms is 36.1 against 28.7 ms in the tabled run). The cause was not measured; building the session factory (catalog
  compilation, mapping verification and SQL rendering) is the first suspect.
- **Hydration is 9 ns slower than hand-written code** with identical allocations. The hypothesis
  at the time was shared generic code with a lookup per call. Benchmark 0002 measured it:
  - most of the gap comes from the benchmark's sealed in-memory reader;
  - the `FromProvider` calls are inlined;
  - the session's shared generic tracker call costs 1 to 2 ns once per row.

  Against the real Npgsql reader, Torpor is within 2% of hand-written code (JIT x64 and Native AOT
  arm64). Nine nanoseconds per row is invisible next to the driver, so it is a development note,
  not a claim.

## After: single-statement flush

The follow-up from the analysis above, approved by the owner: a flush with exactly one write runs it
in autocommit (no `BEGIN`, no `COMMIT`); two or more writes keep the implicit transaction (ADR-0004,
"Implementation details decided in Phase 3, single-statement flush"). Only the two scenarios with a
flush were re-run, for Torpor, EF Core compiled, Dapper and NHibernate, in **one invocation** (same
container, `--launchCount 3`, JIT), measured on 2026-12-03:

```sh
scripts/run-benchmarks.sh --filter '*LoadModifyFlushBenchmarks.Torpor' '*LoadModifyFlushBenchmarks.Dapper' \
  '*LoadModifyFlushBenchmarks.EfCoreCompiled' '*LoadModifyFlushBenchmarks.NHibernate' \
  '*UnchangedFlushBenchmarks.Torpor' '*UnchangedFlushBenchmarks.Dapper' \
  '*UnchangedFlushBenchmarks.EfCoreCompiled' '*UnchangedFlushBenchmarks.NHibernate' \
  --launchCount 3 --artifacts artifacts/benchmarks/single-statement
```

**This run was noisy.** The host was busy (a load average of 11.7 on 10 cores, read once during
the run), and the standard deviations are 76 to 289 µs. Every library is
slower than in the main tables, including the unchanged flush that this change does not touch
(Torpor 326 → 443 µs). So compare rows **within** each "after" column, not before against after;
the "before" columns are the main tables above, from another container.

### Load, modify, flush

| Library | Before mean | Before allocated | After mean | After P50 / P95 / P99 | After StdDev | After allocated |
|---|---:|---:|---:|---:|---:|---:|
| Torpor | 1,011.3 µs | 5.97 KB | 871.0 µs | 860.2 / 1,034.7 / 1,166.9 µs | 86.8 µs | 5.47 KB |
| EF Core compiled | 736.4 µs | 17.94 KB | 857.7 µs | 831.9 / 1,022.6 / 1,087.7 µs | 75.9 µs | 17.78 KB |
| Dapper | 763.3 µs | 5.19 KB | 956.8 µs | 963.6 / 1,116.8 / 1,176.1 µs | 97.7 µs | 5.32 KB |
| NHibernate | 1,056.8 µs | 38.60 KB | 1,472.3 µs | 1,399.5 / 2,027.4 / 2,633.4 µs | 289.1 µs | 38.60 KB |

### Load and flush an unchanged entity (no `UPDATE`)

| Library | Before mean | Before allocated | After mean | After P50 / P95 / P99 | After StdDev | After allocated |
|---|---:|---:|---:|---:|---:|---:|
| Torpor | 325.9 µs | 4.05 KB | 442.6 µs | 412.8 / 680.4 / 865.1 µs | 105.5 µs | 3.96 KB |
| EF Core compiled | 342.1 µs | 6.02 KB | 452.0 µs | 412.8 / 636.3 / 964.4 µs | 113.3 µs | 5.95 KB |
| Dapper | 328.3 µs | 3.84 KB | 415.5 µs | 381.5 / 635.3 / 677.8 µs | 83.0 µs | 3.72 KB |
| NHibernate | 621.9 µs | 29.64 KB | 793.4 µs | 753.3 / 1,073.1 / 1,185.5 µs | 135.2 µs | 29.78 KB |

What the change shows, within the noise:

- **The load-modify-flush loss is gone: Torpor is on par with EF Core compiled and Dapper.** The
  `COMMIT` round trip is gone; that comes from the command log and the tests (the Npgsql scenarios
  assert no `BEGIN`/`COMMIT` for one entity), not from these timings. Before, Torpor was 1.37 times EF Core compiled and 1.32 times
  Dapper. After, the three means lie within about one standard deviation of each other. This run
  does **not** show Torpor beating Dapper: Dapper's own time moved from 763.3 µs (774.6 µs in the
  control) to 956.8 µs, which is noise from the busy host, not a change in Dapper. Both now send a
  `SELECT`, then an `UPDATE`. NHibernate still pays its `COMMIT` and is the slowest.
- **Allocations: Torpor's load-modify-flush allocates about 0.5 KB less** (5.97 → 5.47 KB), against
  a run-to-run drift of about ±0.15 KB: rows the change does not touch moved too (Dapper 5.19 →
  5.32 KB, Torpor's unchanged flush 4.05 → 3.96 KB). That the saving is the implicit transaction's
  objects is an inference, not measured. Torpor is now 0.15 KB above Dapper instead of 0.78 KB.
- **The unchanged flush did not change** relative to the others, as expected, since it sends no
  write: Torpor 442.6 µs against Dapper's 415.5 µs and EF Core compiled's 452.0 µs, inside the
  noise.
- A quieter re-run is needed before quoting absolute times from this section.

## After: DbBatch flush

The next follow-up: a flush of N ≥ 2 writes goes in one `DbBatch`. Over Npgsql, the provider
declares that batch atomic, so the session sends it with no `BEGIN`/`COMMIT`: one round trip
instead of N + 2 (ADR-0004, "Implementation details decided in Phase 3, DbBatch flush"). Two new
end-to-end classes compare three contenders in the same invocation:
- `Torpor`: the batched flush;
- `TorporPerCommand`: a control, Torpor with `WriteBatching.None`, which sends the previous flush
  (`BEGIN`, one command per write, `COMMIT`);
- `EfCoreCompiled`: EF Core's compiled model, which batches its `SaveChanges` too.

The host verified before measuring that each contender inserts N rows for N new orders and sends N
`UPDATE`s (`UpdateAudit`) that store N new notes. Measured on 2026-12-04, JIT, `--launchCount 3`.

- **Insert N** (`InsertManyBenchmarks`): add N new orders to a fresh session or context, one flush.
  The inserted rows are deleted after every iteration, outside the measurement, so the table stays
  at the seed. That needs a fixed `InvocationCount(32)`.
- **Update N** (`UpdateManyBenchmarks`): load N seeded orders by id, change each one's notes, one
  flush. Torpor has no query API yet, so every contender loads with N single-row reads; that cost
  is the same in each row and dominates at N = 100.

```sh
scripts/run-benchmarks.sh --filter '*InsertMany*' '*UpdateMany*' '*LoadModifyFlush*.Torpor' --launchCount 3
scripts/run-benchmarks.sh --filter '*UpdateMany*' '*LoadModifyFlush*.Torpor' --launchCount 3   # re-run, see below
```

**Two invocations, and a busy host.** Docker Desktop restarted during the first invocation (its
server went from 29.9.2 to 29.10.1). The PostgreSQL container died with it, so every benchmark
after the inserts failed with a connection error. The second invocation re-ran those benchmarks
in a fresh container (same image and limits).

Each table below therefore comes from one invocation, and its rows compare within it. The host
was busy: a load average of 5.6 to 10.5 on 10 cores, read before and after the runs. The standard
deviations are wide, and BenchmarkDotNet flagged bimodal distributions for Torpor's insert of 10
and update of 10 and for EF Core's insert of 10. Ratios are more trustworthy than absolute times.

### Insert N new orders (first invocation)

| Contender | N | Mean | P50 / P95 / P99 | StdDev | Ratio | Allocated |
|---|---:|---:|---:|---:|---:|---:|
| Torpor (batch) | 10 | 736.7 µs | 715.8 / 944.5 / 1,074.2 µs | 112.8 µs | 1.00 | 27.44 KB |
| Torpor per command (control) | 10 | 3,545.9 µs | 3,533.3 / 4,230.4 / 4,808.5 µs | 416.6 µs | 4.92 | 29.87 KB |
| EF Core compiled | 10 | 1,278.1 µs | 1,189.8 / 1,928.7 / 2,230.6 µs | 312.7 µs | 1.77 | 139.44 KB |
| Torpor (batch) | 100 | 3,075.9 µs | 3,103.7 / 3,807.9 / 4,180.7 µs | 447.2 µs | 1.00 | 247.75 KB |
| Torpor per command (control) | 100 | 32,306.8 µs | 31,730.0 / 38,534.0 / 39,982.0 µs | 3,085.3 µs | 10.73 | 269.68 KB |
| EF Core compiled | 100 | 4,880.2 µs | 4,993.0 / 6,111.5 / 6,754.1 µs | 779.9 µs | 1.62 | 1,341.11 KB |

### Load N orders, change each, flush (second invocation)

| Contender | N | Mean | P50 / P95 / P99 | StdDev | Ratio | Allocated |
|---|---:|---:|---:|---:|---:|---:|
| Torpor (batch) | 10 | 4.560 ms | 4.538 / 5.371 / 5.76 ms | 0.518 ms | 1.00 | 29.59 KB |
| Torpor per command (control) | 10 | 6.764 ms | 6.758 / 6.884 / 6.90 ms | 0.057 ms | 1.50 | 32.68 KB |
| EF Core compiled | 10 | 4.800 ms | 4.530 / 5.987 / 6.50 ms | 0.568 ms | 1.07 | 129.85 KB |
| Torpor (batch) | 100 | 34.948 ms | 35.017 / 35.697 / 35.97 ms | 0.454 ms | 1.00 | 266.73 KB |
| Torpor per command (control) | 100 | 63.964 ms | 63.992 / 65.211 / 65.95 ms | 0.903 ms | 1.83 | 298.15 KB |
| EF Core compiled | 100 | 37.115 ms | 37.131 / 37.503 / 37.61 ms | 0.246 ms | 1.06 | 1,252.99 KB |

What the data supports:

- **Batching removes the per-write round trips.** Against the control in the same invocation, the
  batched insert is 4.9 times faster at N = 10 and 10.7 times at N = 100. The batched update
  flush saves about 2.2 ms at N = 10 and 29 ms at N = 100, which is the whole gap: the N loads are
  the same work in both rows. The saving grows with N, as removing N + 1 round trips predicts.
  That the round trips are gone comes from the command log, not from these timings: the PostgreSQL
  scenarios assert a single `BATCH` line with no `BEGIN`/`COMMIT`.
- **Against EF Core compiled, Torpor is faster on inserts and on par for updates.** It is 1.6 to
  1.8 times faster on inserts, beyond the spread of either. For updates, 4.56 against 4.80 ms at
  N = 10 lies within one standard deviation. At N = 100 Torpor is about 6% faster (34.9 against
  37.1 ms, with standard deviations of 0.45 and 0.25 ms), on a busy host. This run did not inspect
  the statements EF Core sends.
- **Allocations.** The batched flush allocates 8 to 11% less than the per-command control. It
  allocates between a fifth and a quarter of EF Core compiled's bytes (4.4 to 5.4 times fewer).
  The bytes still grow linearly with N, about 2.4 KB per insert and about 2.6 KB per loaded and
  updated order, most of it Npgsql's per-command and per-parameter objects (an inference, not
  profiled).
- **The single-statement path did not regress in allocation or time.** The 5.54 KB of the second
  invocation, against 5.47 KB in the previous section, compared runs from different days. On the
  same machine and day, `--filter '*LoadModifyFlush*.Torpor'` ran four times on `main` (2623252)
  and four times on this branch, each run with its own container (measured):

  | Run | Job | `main` | This branch |
  |---|---|---|---|
  | 1 (`main` first) | short | 744.2 µs, 5.54 KB | 819.5 µs, 5.45 KB |
  | 2 (`main` first) | short | 782.0 µs, 5.53 KB | 892.6 µs, 5.38 KB |
  | 3 (`main` first) | short | 749.8 µs, 5.51 KB | 764.0 µs, 5.53 KB |
  | 4 (branch first) | default | 781.3 ± 27.6 µs, 5.54 KB | 758.1 ± 19.0 µs, 5.53 KB |

  - The branch's range (5.38 to 5.53 KB) lies within or below `main`'s (5.51 to 5.54 KB); it
    allocated less in three pairs and 0.02 KB more in one, so there is no stable delta to
    attribute. The bytes vary between runs of the same code, probably because an async method allocates its state
    machine box only when an await suspends, which depends on timing (an inference, not
    profiled).
  - In the short runs the branch ran second and was slower; with the order reversed and the
    default job it was faster, within one standard deviation. That points to run order, not code.
  - By field layout (computed, not measured), each session is 32 B larger: the factory reference
    and the 24-byte `AutocommitOutcome` struct. No run shows it, so it was left as is.
  - The executions are shared singletons, so a flush allocates no strategy object.
- Not measured: Native AOT runs of these two classes, and a batch-size cap (ADR-0004 leaves one
  open).

## Not measured, and why

- `ISession` versus sealed `Session` (see above).
- EF Core, Dapper and NHibernate end to end under Native AOT: they rely on reflection or IL emit.
- Npgsql's `GetFieldValue<T>` allocation behaviour is no longer on this list: benchmark 0002
  measured it (0 B for `Guid`, `int`, `decimal` and `DateTimeOffset`; a `string` allocates only
  itself).
- EF Core precompiled queries and EF Core under Native AOT (see Method).
- Tuning the `UPDATE` cache bound (64 masks per entity, ADR-0004): every benchmark changes one
  column, so it never approaches the bound.
- Linux, or a database outside Docker Desktop's VM.
