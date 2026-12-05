# Benchmark 0002: the hydration gap to hand-written code

Phase 2, item 6, of `plans/query-apis-sql-and-ast.md`. Benchmark 0001 measured the generated
`OrderPersistence.Hydrate` at 22.2 ns against 13.3 ns for hand-written typed getters on an
in-memory reader. It guessed that shared generic code was the cause, with a runtime lookup per
call. This report:

- finds the actual cause;
- re-measures the gap under JIT (Linux x64, Docker cloud sandbox) and Native AOT (macOS arm64);
- adds a benchmark against the real Npgsql reader, and one that reaches `Hydrate` the way the
  session does;
- records what each getter allocates.

Measured on 2026-12-04. **Development notes, not a public claim.**

**Read this first.**

- **Most of the 9 ns came from the benchmark, not from Torpor's code.** The hand-written rows called
  the getters on the sealed `InMemoryOrderReader`, and Torpor's generated code receives a
  `DbDataReader`. Through the sealed type, the JIT inlines that reader's tiny typed getters, with no
  type guard and no generic virtual dispatch, and so does ILC. A real driver's getters are too large
  for that to matter. Hand-written code that builds the order the same way, through `DbDataReader`,
  runs level with Torpor's direct call: 33.1 against 33.9 ns (JIT, x64), and 36.3 against 35.7 ns
  (Native AOT, arm64).
- **Shared generics cost about 1 to 2 ns per row, once per row, not once per call.**
  - The session reaches `Hydrate` through a virtual call on the abstract tracker, whose override is
    shared generic code. A replica of that shape adds 1.5 ns (JIT, x64) and 1.1 ns (Native AOT) on
    the in-memory reader, and 1.7 ns (Native AOT) on the real reader, where it is about 0.5% of a
    row.
  - Inside `Hydrate` the `FromProvider<TConverter, …>` calls cost nothing measurable. Under JIT on
    arm64 the disassembly shows each one inlined. Under Native AOT it was not inspected, but direct
    converter calls measured the same.
- **Against the real driver, Torpor is within 2% of hand-written code on the sealed
  `NpgsqlDataReader`.** That is 340.1 against 333.9 ns per row under JIT (x64, run-to-run noise of
  about 10 ns), and 306.0 against 301.8 ns under Native AOT (arm64). Through `DbDataReader`,
  hand-written code takes 334.8 and 307.9 ns.
- **`GetFieldValue<T>` allocates nothing** for the value types Torpor reads (`Guid`, `int`,
  `decimal`, `DateTimeOffset`). A `string` allocates the string itself (48 B for an 11-character
  value), whichever getter reads it.
- **Phase 3 (the new contract) is recorded in its own section** near the end: Torpor sits level
  with hand-written code through `DbDataReader` under JIT and Native AOT x64. Under Native AOT x64,
  the sealed reader is up to 5% faster than code that goes through `DbDataReader`, so the 2%
  baseline fails there, on `main` as on the branch.
- **No generator change.** Nothing cheap is left to fix. Two costs remain:
  - the reader is a `DbDataReader`: virtual calls, plus one generic virtual call per
    `GetFieldValue<T>` column, about 4 to 6 ns per row under Native AOT;
  - the tracker's shared generic dispatch, 1 to 2 ns per row.

  Both proposals for Phase 3 are at the end of this report.

## Environment

| | JIT (published here) | Native AOT and the throwaway project |
|---|---|---|
| Host | Docker cloud sandbox, medium (4 vCPU / 8 GiB), AMD EPYC 2.65 GHz, Debian 13, linux/amd64 | Apple M1 Pro, 10 cores, 16 GB, macOS 26.7.3 (25G342) |
| Runtime | .NET 10.0.15, X64 RyuJIT x86-64-v3 | .NET 10.0.15 Arm64 RyuJIT; Native AOT with ILCompiler 10.0 |
| PostgreSQL | 17.12 (`postgres:17-alpine`, x86_64), `--cpus 2 --memory 2g`, Docker 29.10.1 in the sandbox | 17.11 (`postgres:17-alpine`, aarch64), `--cpus 2 --memory 2g`, Docker Desktop 29.10.1 (6 CPUs, 3.8 GiB VM) |
| Load | dedicated sandbox | a busy laptop: load average 3 to 6 |

Both use SDK 11.0.100, BenchmarkDotNet 0.15.8 with `MemoryDiagnoser` and the default job, and
Npgsql 11.0.0. The committed rows ran with `--launchCount 3` on both hosts. The throwaway project
used one launch. The cloud run's real-reader rows have standard deviations of 3 to 11 ns. Treat
differences under about 10 ns on that table as noise.

## Method

1. **Disassembly.** `[DisassemblyDiagnoser]` refuses to run on macOS ("Only Windows and Linux are
   supported"), so the JIT printed the code on arm64: `DOTNET_JitDisasm` and
   `DOTNET_JitStdOutFile`, set on a BenchmarkDotNet run, whose benchmark process inherits them.
   That captures the Tier1 code (with dynamic PGO) that BenchmarkDotNet measures. `Hydrate` and the
   shared `FromProvider` instantiations were inspected. The ILC output was not.
2. **Variants of hand-written code, one factor each.** A throwaway BenchmarkDotNet project, not
   committed, macOS arm64. It had a copy of the in-memory reader, and a verbatim copy of the
   generated `Hydrate` body (the "replica"), taken from `obj/…/OrderMapping.g.cs`, with its own
   `[UnsafeAccessor]`s. Its variants:
   - the replica called directly, through a static generic wrapper method and through a struct type
     argument;
   - the replica with the converters called directly instead of through `FromProvider`;
   - the replica and the hand-written code, each through `DbDataReader` and through the sealed
     reader type;
   - the replica reading `placed_at` with `GetDateTime` instead of `GetFieldValue<DateTimeOffset>`;
   - the hydrate in ADR-0006's shape, `Hydrate<TColumns>(reader, columns, id)`;
   - single getters on the sealed and the base type.

   That program had only one `DbDataReader` subclass, so ILC devirtualized every getter. Its Native
   AOT numbers do not stand for a real application, and this report only uses them where it says
   so.
3. **The committed benchmarks.** Both classes have the same rows:
   - **Torpor**: the generated `Hydrate` through a static generic method called with exact type
     arguments (`GeneratedHydration`). Both compilers can resolve that call statically.
   - **TorporThroughTracker**: the session's shape. A replica of the abstract
     `EntityTracker<TEntity, TId>` (`EntityLoader`), held in a field typed as the base, whose
     override `GeneratedEntityLoader<TEntity, TId, TSnapshot, TPersistence>.Load` is
     `[MethodImpl(NoInlining)]`. Over `Order` and `OrderPersistence` it runs as shared generic code
     and reaches `TPersistence.Hydrate` through the class's generic dictionary. It is a replica
     because the real tracker is internal to the core, and its `Load` also tracks, so a second call
     would not hydrate again.
   - **HandWritten…**: `HandWrittenHydration`, written to build the order exactly as the generated
     code does (same accessors, converters and getters, reader as a parameter). It has one overload
     per reader type, so these rows differ from Torpor only in the reader's static type.
   - The in-memory class keeps benchmark 0001's rows (`HandWrittenTypedGetters`,
     `HandWrittenGetFieldValue`, `Dapper`) for continuity. Dapper's row parser has its own setup,
     so the other rows run under Native AOT.

   `NpgsqlRowBenchmarks` runs one query in its setup and keeps the real `NpgsqlDataReader`
   positioned on the row. The default, non-sequential behaviour lets every column be read again,
   so each operation measures getters and hydration against the driver with no round trip. The
   setup hydrates once with every reader and compares the result with the seeded row, so a
   column-order mistake fails the run. Swapping `number` and `notes` in the query was checked to
   fail it.

```sh
scripts/run-benchmarks-cloud.sh -- --filter '*HydrationBenchmarks*' '*NpgsqlRowBenchmarks*' --launchCount 3
scripts/run-benchmarks.sh --filter '*HydrationBenchmarks.Torpor*' '*HydrationBenchmarks.HandWritten*' \
  '*NpgsqlRowBenchmarks.Torpor*' '*NpgsqlRowBenchmarks.HandWritten*' --runtimes nativeaot10.0 \
  --launchCount 3 --artifacts artifacts/benchmarks/hydration-tracker-aot
```

The cloud run was sandbox `torpor-bench-20261204-214438-12592-11690`, and took 28 minutes end to
end, setup included.

## The cause

### Evidence 1: the gap follows the reader's static type, not the code

Throwaway project, JIT, arm64, one invocation:

| Variant | Mean | P50 | P95 | Allocated |
|---|---:|---:|---:|---:|
| Generated `Hydrate` (`DbDataReader`) | 21.18 ns | 21.17 ns | 21.30 ns | 104 B |
| Hand-written, `DbDataReader` | 21.37 ns | 21.32 ns | 21.58 ns | 104 B |
| Hand-written, sealed `InMemoryOrderReader` | 13.20 ns | 13.19 ns | 13.31 ns | 104 B |
| Replica of the generated body, sealed `InMemoryOrderReader` | 13.70 ns | 13.62 ns | 14.17 ns | 104 B |

The generated body, retyped to take the sealed reader, runs as fast as the hand-written code; the
hand-written code, given a `DbDataReader`, runs as slow as Torpor. The committed benchmarks
confirm it on x64 and under Native AOT (tables below).

### Evidence 2: `FromProvider` costs nothing inside `Hydrate`

Same project, a separate JIT invocation (all through `DbDataReader`):

| Variant | Mean | P50 | P95 |
|---|---:|---:|---:|
| Replica, called directly | 21.38 ns | 21.37 ns | 21.49 ns |
| Replica, converters called directly (no `FromProvider`) | 21.30 ns | 21.27 ns | 21.40 ns |
| Replica, through a static generic wrapper method (class type argument) | 21.22 ns | 21.20 ns | 21.41 ns |
| Replica, through a struct type argument (fully specialized) | 21.19 ns | 21.19 ns | 21.26 ns |

The disassembly shows why, under JIT on arm64:

- **The shared body does look up its dictionary.** `FromProvider[System.__Canon, OrderId, Guid]`,
  compiled on its own at Tier1, loads its generic dictionary from the hidden context argument and
  tail-calls the converter through a dictionary slot (two loads and an indirect branch).
- **`Hydrate` never calls that body.** In `Hydrate`'s Tier1 code, every conversion call site
  passes no generic-context argument:
  - the `OrderId` conversion is called with the `Guid` in the first two registers;
  - the status and currency conversions are called with the string in the first register;
  - the `OrderNumber` conversion (its whitespace check and `Trim`) is inlined outright.

  Each `FromProvider` call is therefore inlined, and its `TConverter.FromProvider` resolved
  statically. The only JIT helpers in `Hydrate` are allocation (2), write barriers (3), one throw
  and the generic virtual dispatch of Evidence 3.

The static wrapper method in the throwaway project is trivial, so the JIT most likely inlined it
as well. Its row says nothing about the session's shared call. The committed
`TorporThroughTracker` row measures that call instead.

### Evidence 3: what `DbDataReader` costs

In the generated `Hydrate`'s Tier1 code, dynamic PGO guards each non-generic getter with a type
check against `InMemoryOrderReader` and inlines the fast path (guarded devirtualization). The one
call it cannot treat that way is `GetFieldValue<DateTimeOffset>`, a generic virtual method: it
goes through `CORINFO_HELP_VIRTUAL_FUNC_PTR` and an indirect call on every row. Isolated, JIT,
arm64:

| Call | Mean |
|---|---:|
| `GetFieldValue<DateTimeOffset>` through `DbDataReader` (generic virtual) | 2.24 ns |
| The same on the sealed type | 0.00 ns (inlined) |
| Replica through `DbDataReader`, `GetDateTime` instead of `GetFieldValue<DateTimeOffset>` | 18.82 ns (−2.5 ns) |

The rest of the JIT gap (18.8 against 13.7 ns) is, by inference (not isolated), the type guards
plus what inlining through the sealed type can fold: the status column reads the literal
`"placed"`, for example, which lets the converter's `switch` fold too. A real driver's getters are
too large to inline, so that part does not exist outside this benchmark.

### Evidence 4: ILC and `GetFieldValue<T>` on the sealed reader

Under Native AOT, `HandWrittenGetFieldValue` (benchmark 0001's row, `GetFieldValue<T>` for every
column on the **sealed** reader) takes 37.7 ns, against 22.9 ns for the typed getters on the same
reader. So ILC does not do for `GetFieldValue<T>` what it does for the typed getters. Single calls
in the throwaway project (sealed reader, Native AOT):

| Call | Mean |
|---|---:|
| `GetString(1)` | 0.01 ns |
| `GetFieldValue<string>(1)` | 1.62 ns |
| `GetInt32(5)` | 0.06 ns |
| `GetFieldValue<int>(5)` | 0.66 ns |
| `GetFieldValue<DateTimeOffset>(4)` | 0.56 ns |

`GetFieldValue<T>` is not folded to its one live branch the way the JIT folds it (0.00 ns for all
of these under JIT). `string` costs the most. That fits a shared `GetFieldValue<__Canon>`
instantiation, where the `typeof(T)` tests and the cast run at run time, but the ILC output was
not inspected. These calls account for about 6 to 7 ns of the 15 ns difference; the rest is
unexplained. The claim about inlining through the sealed type is therefore limited to the typed
getters.

## Re-measured: the committed benchmarks

### In-memory reader (`HydrationBenchmarks`)

| Method | JIT x64 mean | JIT x64 P50 / P95 | Native AOT arm64 mean | Native AOT P50 / P95 | Allocated |
|---|---:|---:|---:|---:|---:|
| Torpor (direct generic call) | 33.89 ns | 33.71 / 35.30 ns | 35.72 ns | 35.70 / 35.97 ns | 104 B |
| Torpor through the tracker shape | 35.39 ns | 35.20 / 36.50 ns | 36.83 ns | 36.66 / 37.65 ns | 104 B |
| Hand-written (same build), sealed reader | 24.71 ns | 24.59 / 25.61 ns | 20.16 ns | 20.10 / 20.50 ns | 104 B |
| Hand-written (same build), `DbDataReader` | 33.11 ns | 33.06 / 33.86 ns | 36.31 ns | 36.27 / 37.49 ns | 104 B |
| 0001's hand-written typed getters, sealed reader | 24.80 ns | 24.76 / 25.63 ns | 22.94 ns | 22.86 / 23.40 ns | 104 B |
| 0001's hand-written `GetFieldValue<T>`, sealed reader | 24.78 ns | 24.74 / 25.25 ns | 37.72 ns | 37.43 / 39.05 ns | 104 B |
| Dapper row parser, then the same restoration (JIT only) | 95.71 ns | 95.48 / 99.86 ns | n/a | n/a | 320 B |

On x64 the gap to the sealed hand-written rows is 9.2 ns, in line with the unpublished 10–12 ns
cloud calibration runs. Hand-written code through `DbDataReader` is 0.8 ns faster than Torpor's
direct call under JIT and 0.6 ns slower under Native AOT. The tracker shape adds 1.5 ns (JIT) and
1.1 ns (Native AOT).

A local arm64 JIT run of the same rows (`hydration-tracker-jit`, three launches, busy host) agreed:

| Row | Mean |
|---|---:|
| Torpor (direct generic call) | 21.50 ns |
| Torpor through the tracker shape | 23.42 ns (+1.9 ns) |
| Hand-written, sealed reader | 14.26 ns |
| Hand-written, `DbDataReader` | 23.15 ns (P95 25.74 ns) |

### Real Npgsql reader (`NpgsqlRowBenchmarks`)

One seeded row (every column non-null), the reader positioned once:

| Method | JIT x64 mean | JIT x64 P50 / P95 | Native AOT arm64 mean | Native AOT P50 / P95 | Allocated |
|---|---:|---:|---:|---:|---:|
| Torpor (direct generic call) | 340.1 ns | 343.5 / 352.1 ns | 306.0 ns | 305.7 / 308.2 ns | 272 B |
| Torpor through the tracker shape | 344.5 ns | 344.2 / 348.9 ns | 307.7 ns | 307.6 / 309.6 ns | 272 B |
| Hand-written (same build), sealed `NpgsqlDataReader` | 333.9 ns | 337.6 / 344.5 ns | 301.8 ns | 301.4 / 304.9 ns | 272 B |
| Hand-written (same build), `DbDataReader` | 334.8 ns | 330.8 / 347.7 ns | 307.9 ns | 307.7 / 310.0 ns | 272 B |

- **JIT (x64).** Every row is within 2% of the others, inside the run-to-run noise: standard
  deviations of 3 to 11 ns, and P50 ranking different from mean ranking. The local arm64 JIT run
  gave the same picture with less noise: Torpor 233.8, tracker 236.0, sealed 229.7, `DbDataReader`
  232.4 ns.
- **Native AOT (arm64).** The sealed type saves 4.2 ns against Torpor and 6.1 ns against
  hand-written code through `DbDataReader`, the cost of dispatch through the base class. The
  tracker shape adds 1.7 ns. All of it is invisible next to a 300 µs round trip.
- **Allocations.** The 272 B are the entity (104 B) and the four strings the driver decodes
  (168 B). The in-memory reader returns literals, hence its 104 B.

**Earlier asymmetric rows (withdrawn).** In this report's first runs, the hand-written rows went
through benchmark 0001's `OrderRestoration` and read `this._row` once per getter.
`HandWrittenDbDataReader` was then 6 to 10 ns slower than both Torpor and the sealed row under JIT
(macOS: 236.7 against 226.5 and 227.6 ns). With the symmetric `HandWrittenHydration`, that gap is
gone. The two factors (the construction path and the field reloads) were not separated.

### `GetFieldValue<T>` allocations through the real driver

Each getter called through `DbDataReader` on the positioned row. The macOS columns come from this
report's first runs (one launch); the getter rows have not changed since.

| Column (PostgreSQL type) | Getter | JIT x64 | JIT arm64 | Native AOT arm64 | Allocated |
|---|---|---:|---:|---:|---:|
| `id` (`uuid`) | `GetGuid` | 25.09 ns | 17.36 ns | 17.11 ns | 0 B |
| `id` (`uuid`) | `GetFieldValue<Guid>` | 29.13 ns | 17.04 ns | 18.17 ns | 0 B |
| `number` (`text`) | `GetString` | 39.45 ns | 24.53 ns | 36.97 ns | 48 B |
| `number` (`text`) | `GetFieldValue<string>` | 42.19 ns | 29.15 ns | 39.64 ns | 48 B |
| `notes` (`text`) | `IsDBNull` | 4.48 ns | 3.69 ns | 4.09 ns | 0 B |
| `placed_at` (`timestamptz`) | `GetDateTime` | 14.78 ns | 12.72 ns | 13.40 ns | 0 B |
| `placed_at` (`timestamptz`) | `GetFieldValue<DateTimeOffset>` | 17.72 ns | 12.68 ns | 16.77 ns | 0 B |
| `version` (`integer`) | `GetInt32` | 11.33 ns | 10.02 ns | 12.41 ns | 0 B |
| `version` (`integer`) | `GetFieldValue<int>` | 16.06 ns | 11.00 ns | 13.44 ns | 0 B |
| `total_amount` (`numeric`) | `GetDecimal` | 65.94 ns | 49.96 ns | 48.01 ns | 0 B |
| `total_amount` (`numeric`) | `GetFieldValue<decimal>` | 65.34 ns | 48.40 ns | 49.05 ns | 0 B |

`GetFieldValue<T>` neither boxes nor allocates for the value types Torpor reads, on either
architecture. The 48 B per `string` is the string itself: an 11-character value, the same with
either getter. The typed getters and `GetFieldValue<T>` cost about the same (0 to 5 ns apart, with
the typed getter mostly ahead), so the generator's choice between them (ADR-0004, Decision 2) does
not need to change.

## What was fixed

- **No generator change.** Nothing cheap is left. Torpor's generated code is as fast as
  hand-written code that builds the order the same way from the same `DbDataReader`. Removing
  `FromProvider` saves nothing, since it is already inlined. The generic virtual `GetFieldValue<T>`
  cannot be avoided for types `DbDataReader` has no typed getter for (`DateTimeOffset`).
- **The benchmarks.**
  - Both classes now have the session's shape (`TorporThroughTracker`) and symmetric hand-written
    rows.
  - The in-memory rows run under Native AOT.
  - `NpgsqlRowBenchmarks` measures hydration against the real driver and checks the row it
    measures.

## Carry-over to ADR-0006's `Hydrate<TColumns>` (Phase 3)

- **Carries over.** The reader stays a `DbDataReader`, so dispatch through it remains: virtual
  getters, and a generic virtual `GetFieldValue<T>` for types without a typed getter.
  `FromProvider` should stay inlined inside a method specialized for a struct `TColumns`. The
  session will call `Hydrate<OrderedColumns>` from the same shared tracker code, a generic method
  call from shared code, so the tracker's 1 to 2 ns per row should carry over, or grow. None of
  this was measured in the new shape against the real driver.
- **ADR-0006's claim, qualified.** Decision 8 says that with `OrderedColumns`, "after
  specialization get-by-id reads the same constant ordinals as today", and that specialization
  "leaves no runtime cost to measure". The ordinals do fold to constants after inlining. But the
  JIT decides whether to inline a getter before that. On the in-memory reader under JIT (arm64,
  throwaway project), a replica of the new shape took 26.5 to 27.7 ns against 21.1 to 22.3 ns for
  today's `Hydrate`. That is about 5 ns more, although the replica neither reads nor converts the
  key (unequal work, in its favour). The ordinals arrive through `columns[i]`, so the inliner kept
  `GetString` as a call.
- **Native AOT: unmeasured.** The throwaway project's Native AOT numbers for the new shape compare
  unequal work, in a closed-world program, so this report draws no conclusion from them. Phase 3
  must measure `ReadId<TColumns>` plus `Hydrate<TColumns>` against today's `Hydrate`, on
  `NpgsqlRowBenchmarks`, under JIT and Native AOT (Phase 3 Verification Plan).

## Proposals for Phase 3 (not adopted)

**1. Hoist the row loop into the tracker** (the shared-generic cost). The session pays one virtual
call into shared generic code, plus a dictionary lookup for `TPersistence.Hydrate`, per row: 1.1
to 1.9 ns. Phase 5's `List` and `AsyncEnumerable` will hydrate many rows per query. If the tracker
exposes a loop (`LoadAll(reader, …)`), the session makes one virtual call per query, and the
dictionary lookup inside a loop in shared code can be hoisted out of it. Unmeasured. It is worth
trying because the change stays inside the core and does not touch generated code. Judge it on a
many-row benchmark, which does not exist yet.

**2. A provider-typed struct reader** (the `DbDataReader` cost). Not recommended.

- *Benefit.* Up to about 6 ns per row under Native AOT against Npgsql, and nothing measurable under
  JIT.
- *Shape.* The hydrate would take the adapter's reader as a struct type argument, for example
  `Hydrate<TReader, TColumns>(TReader reader, TColumns columns, TId id) where TReader : struct, IRowReader`,
  with `Torpor.Npgsql` providing `NpgsqlRowReader` over the sealed `NpgsqlDataReader`.
- *Why a struct.* Under Native AOT, a class type argument would not do: ILC compiles it as shared
  code and cannot devirtualize the getters there. The JIT's dynamic PGO already guards and
  devirtualizes them, so JIT has nothing left to gain. Struct specialization makes every getter a
  direct call.
- *Costs:*
  - a provider-level reader port in the core contract;
  - one hydrate instantiation per adapter and per `TColumns`;
  - a binary break in generated code;
  - carrying `TReader` up to the tracker. `Session` calls `EntityTracker<TEntity, TId>.Load(DbDataReader)`
    through an abstract override. A struct reader needs either a generic virtual `Load<TReader>`,
    which brings back the dispatch the change removes, or one tracker instantiated per provider
    and entity, composed by the adapter, which moves the composition of the session into the
    adapter.

Recommendation: do not adopt it unless a hydration-bound workload (thousands of rows per query,
under Native AOT) shows the 1 to 2% in a profile. Keep `DbDataReader` in ADR-0006's shape.

## Phase 3: the new hydration contract (`ReadId<TColumns>` and `Hydrate<TColumns>`)

Measured on 2026-12-04 and 2026-12-05 for Phase 3, item 3 (ADR-0006, Decision 8), on `main`
(`a26326f`) and on `refactor/hydration-contract` (`737a990`). **Development notes, not a public
claim.**

**What changed in the rows.** All four rows on the branch read the key once and then hydrate with
it.

- `Torpor` calls the generated `ReadId<OrderedColumns>`, then `Hydrate<OrderedColumns>(reader, columns,
  id)` (`GeneratedHydration.ReadIdAndHydrate`).
- `TorporThroughTracker` replicates the new `EntityTracker.Load(reader, requestedId)`: `ReadId`, one
  `EqualityComparer<TId>.Default.Equals` against the requested identifier, then `Hydrate`, from
  shared generic code. On `main` the replica called only `Hydrate`, while the real tracker also
  called `IdOf` through the same dispatch. The branch replica makes the same calls as the real
  tracker, so its row is not directly comparable with `main`'s.
- `HandWritten…` read the key into an `OrderId` first, then build the order with it, at constant
  ordinals (what `OrderedColumns` folds to), so they stay symmetric with the generated code.

**Method.**

- `scripts/run-benchmarks-cloud.sh -- --filter '*NpgsqlRowBenchmarks.Torpor*'
  '*NpgsqlRowBenchmarks.HandWritten*' --launchCount 3`, plus `--runtimes nativeaot10.0` for
  Native AOT. `main` ran from a temporary worktree.
- Every run used its own medium sandbox: 4 vCPU / 8 GiB, AMD EPYC 2.65 GHz, Debian 13, linux/amd64.
  The software was .NET 10.0.15, SDK 11.0.100, BenchmarkDotNet 0.15.8, and PostgreSQL 17 in Docker
  (`--cpus 2 --memory 2g`).
- `main` and the branch ran at the same time, in separate sandboxes. The Native AOT pair ran twice,
  because the first branch run showed a tracker cost that the second did not reproduce.
- Sandboxes:

  | Run | `main` | branch |
  |---|---|---|
  | JIT x64 | `torpor-bench-20261204-235910-72287-29970` | `torpor-bench-20261205-000756-74668-23535` |
  | Native AOT x64, run 1 | `torpor-bench-20261204-235911-72385-25795` | `torpor-bench-20261205-000758-74727-2096` |
  | Native AOT x64, run 2 | `torpor-bench-20261205-003022-78428-16695` | `torpor-bench-20261205-003025-78494-31658` |

- Comparisons are made within one run. Across sandboxes the same row moves by up to 20 ns (for
  example, the sealed row under JIT: 334.9 on `main` against 325.2 ns on the branch, with identical
  hand-written code).
- Within one run, the per-launch means of a single row spread by up to about 23 ns under JIT and
  13 ns under Native AOT. That spread is the run-to-run margin used below.

**JIT x64** (mean; P50 / P95; every row allocates 272 B):

| Row | `main` | vs sealed | branch | vs sealed |
|---|---:|---:|---:|---:|
| Torpor | 335.1 ns; 335.7 / 337.6 | +0.1% | 326.7 ns; 327.2 / 339.3 | +0.5% |
| TorporThroughTracker | 363.7 ns; 371.2 / 375.8 | +8.6% | 324.7 ns; 325.1 / 328.7 | −0.2% |
| Hand-written, sealed `NpgsqlDataReader` | 334.9 ns; 335.7 / 341.5 | | 325.2 ns; 325.2 / 334.2 | |
| Hand-written, `DbDataReader` | 346.5 ns; 346.3 / 353.1 | +3.5% | 330.0 ns; 329.4 / 337.3 | +1.5% |

`main`'s tracker row is that run's outlier: its launches gave 369.5, 346.3 and 374.6 ns. On the
branch, every row is within 1.5% of the sealed row.

**Native AOT x64** (mean; P50 / P95; 272 B everywhere):

| Row | `main` run 1 | `main` run 2 | branch run 1 | branch run 2 |
|---|---:|---:|---:|---:|
| Torpor | 498.4; 500.3 / 506.1 | 507.2; 506.0 / 513.9 | 477.1; 475.4 / 484.7 | 487.2; 485.2 / 496.1 |
| TorporThroughTracker | 499.7; 499.6 / 504.4 | 502.9; 503.1 / 508.7 | 488.6; 488.1 / 495.7 | 489.6; 492.1 / 494.1 |
| Hand-written, sealed | 488.2; 488.6 / 493.6 | 484.8; 486.1 / 487.5 | 469.7; 469.1 / 474.9 | 467.5; 465.2 / 476.7 |
| Hand-written, `DbDataReader` | 484.5; 482.6 / 498.8 | 510.4; 491.9 / 553.3 | 487.1; 486.5 / 495.3 | 490.8; 490.3 / 498.0 |

The same table as ratios, each against its own run's sealed row:

| Row | `main` run 1 | `main` run 2 | branch run 1 | branch run 2 |
|---|---:|---:|---:|---:|
| Torpor | +2.1% | +4.6% | +1.6% | +4.2% |
| TorporThroughTracker | +2.4% | +3.7% | +4.0% | +4.7% |
| Hand-written, `DbDataReader` | −0.8% | +5.3% (one launch at 551.8 ns) | +3.7% | +5.0% |

- **Against the hand-written rows.** On the branch, Torpor and the tracker shape stay within the
  run-to-run margin of the hand-written `DbDataReader` row. That row builds the order the same way
  from the same static reader type: Torpor is 2.1% and 0.7% below it, the tracker 0.3% above it
  and 0.2% below it. Under JIT, both are level with every hand-written row.
- **Against the sealed row, under Native AOT x64, the 2% baseline does not hold, on `main` or on
  the branch.** Torpor is more than 2% above the sealed row in three of the four runs, and the
  tracker shape in all four.
  - In both branch runs, hand-written code through `DbDataReader` is itself 3.7 and 5.0% slower
    than the same code on the sealed reader, 17 to 23 ns per row. This report measured 4 to 6 ns
    on arm64.
  - On `main`, run 1 shows no such gap, and run 2's +5.3% comes from one launch (by median,
    +1.2%).
  - Code that receives a `DbDataReader` cannot sit within 2% of the sealed reader when
    hand-written code through that same type does not.
  - The 2% figure came from the arm64 Native AOT run in this report: 306.0 against 301.8 ns.
  - x64 Native AOT had not been measured before #29 gave the sandbox its toolchain.
- **The tracker cost.** In branch run 1 the tracker shape took 11.5 ns more than the direct call;
  run 2 measured 2.4 ns. On `main`, the same difference was +1.3 and −4.3 ns. One run is not
  enough to separate a cost of a few nanoseconds from the noise.
- **Branch against `main`.** No regression beyond noise.
  - Against each run's sealed row, Torpor is 1.6 and 4.2% above it on the branch, against 2.1 and
    4.6% on `main`.
  - The tracker shape is 4.0 and 4.7% above it on the branch, against 2.4 and 3.7% on `main`. That
    is within the per-launch spread, and `main`'s replica made one dispatched call fewer than the
    session does.
  - The absolute means are lower on the branch in every row, but they come from different sandboxes.
- **Allocations.** 272 B in every row, as before. `Get` no longer allocates the entity that it
  hydrated and dropped when the row was already tracked. No row here measures that case.

**Local JIT gate.**

- Rows: `scripts/run-benchmarks.sh --filter '*GetByIdBenchmarks.Torpor'
  '*LoadModifyFlushBenchmarks.Torpor'`, default job.
- Rounds: four interleaved rounds of `main` (a worktree) and the branch, on the same machine and
  day.
- Machine: Apple M1 Pro, macOS 26.7.3, .NET 10.0.15 Arm64 RyuJIT, PostgreSQL 17 in Docker
  (`--cpus 2 --memory 2g`).
- Load: before each run the script waited, at most 20 minutes, for a 1-minute load average below
  4. Every run started between 3.52 and 3.98. The 5-minute averages were 5.6 to 7.9, so the
  machine was not idle: the desktop apps kept it near 4, and each run's own build raised it.
- An earlier attempt was discarded because the `sbx` client polling the concurrent cloud runs
  kept the load above 10. It contributes no numbers here.

| Round | `main` get by id | branch get by id | `main` load-modify-flush | branch load-modify-flush |
|---|---:|---:|---:|---:|
| 1 | 357.8 µs, 4.04 KB | 350.9 µs, 4.05 KB | 784.4 µs, 5.38 KB | 781.2 µs, 5.36 KB |
| 2 | 356.8 µs, 3.92 KB | 367.7 µs, 3.94 KB | 775.4 µs, 5.42 KB | 849.4 µs, 5.51 KB |
| 3 | 377.2 µs, 4.05 KB | 346.0 µs, 4.05 KB | 840.7 µs, 5.40 KB | 872.5 µs, 5.51 KB |
| 4 | 372.6 µs, 3.94 KB | 366.4 µs, 4.05 KB | 858.0 µs, 5.50 KB | 840.6 µs, 5.36 KB |
| Range | 356.8–377.2 µs, 3.92–4.05 KB | 346.0–367.7 µs, 3.94–4.05 KB | 775.4–858.0 µs, 5.38–5.50 KB | 781.2–872.5 µs, 5.36–5.51 KB |

- **Get by id.** The branch's allocations fall within `main`'s range. Its means fall within it or
  below it (346.0 and 350.9 µs).
- **Load-modify-flush.** Outside `main`'s range, by a little:
  - one branch mean, 872.5 µs, is 1.7% above `main`'s slowest run;
  - the branch's allocations, 5.36–5.51 KB, extend `main`'s range by 20 B at the bottom and 10 B
    at the top.

  `main`'s own allocations move by 120 to 130 B between runs of the same code (3.92–4.05 KB for
  get by id). The branch allocates the same objects on this path: the row is not tracked, so one
  entity is hydrated, as before. These edges therefore look like noise, but by the letter of the
  criterion this row did not pass cleanly.

## Not measured, and why

- Native AOT on Linux x64, and JIT disassembly on x64: the sandbox has no Native AOT toolchain, and
  the disassembly was taken on the Mac (where `DisassemblyDiagnoser` does not run).
- Native AOT disassembly: the Native AOT numbers support the conclusions, but the ILC output
  (`FromProvider` inlining, `GetFieldValue<__Canon>`) was not inspected.
- The real `EntityTracker`: the rows use a replica of its call shape (see Method).
- Rows with NULLs, and many rows per query: every seeded row is non-null, and the positioned reader
  re-reads one row. A `List` over thousands of rows (Phase 5) also measures `Read()` and buffer
  handling, which this report does not.
- Types the sample does not map (`DateOnly`, `byte[]`, arrays, `jsonb`): their `GetFieldValue<T>`
  allocations are unmeasured.
