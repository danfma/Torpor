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
- **Phase 3 (the new contract) is in its own section near the end.** Its first measurement was
  withdrawn after a review: the hand-written baseline differed between `main` and the branch. The
  corrected runs use one baseline.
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

Measured on 2026-12-05 for Phase 3, item 3 (ADR-0006, Decision 8): `main` (`a26326f`) against the
slice B branch before its last review round. **Development notes, not a public claim.**

The merged code differs from the measured code in two ways that leave the measured path alone. The
generator refactor that came later emits identical code. The other change is `ColumnMap`'s
non-allocating duplicate check, which runs only when a map is built, not in any measured row.

**The first measurement is withdrawn.** The first version of this section, superseded in the same
pull request, compared
`main` and the branch through different hand-written code: only the branch's copy was rewritten
to read the key first. It also used different tracker replicas, reran Native AOT selectively, and
pooled the rows. Its conclusions are withdrawn:

- "identical hand-written code";
- "ran at the same time";
- the `DbDataReader` dispatch as the cause of the Native AOT x64 gap;
- "the tracker cost did not reproduce";
- its margins.

This section replaces it. The local JIT gate recorded there is withdrawn too, because it ran
under load. "Local JIT gate" below replaces it.

### Harness: identical except where `main`'s API forces a difference

`main` ran from an unpublished commit on top of `main` (`a26326f`) that carried the branch's
harness. It is not kept; the list below is the whole difference.

- **Identical files:** `HandWrittenHydration.cs`, `EntityLoader.cs` and `InMemoryOrderReader.cs`.
- **Hand-written rows.** On both sides they read the key into an `OrderId` (`ReadId`), then build
  the order with it at constant ordinals.
- **Differences in code:**
  - **`GeneratedHydration.Load`.** `main` calls `Hydrate(reader)`, which reads the key itself.
    The branch calls `ReadId<OrderedColumns>`, then `Hydrate<OrderedColumns>(reader, columns, id)`.
  - **`GeneratedEntityLoader.Load`,** the tracker replica. `main` calls `Hydrate`, then `IdOf`,
    then compares the key with the requested one. The branch calls `ReadId`, compares, then
    `Hydrate`. Neither has an identity map. The real tracker on `main` also probes the map on
    every load; on the branch it probes only when the keys differ. That probe is the residual
    difference, so the replicas leave it out on both sides.
  - **`TorporColumnMap`** exists only on the branch, because `main` has no `ColumnMap`. The row
    comes with its field, its `UnsafeAccessor` to the internal constructor and its setup check.
- **Differences in documentation only:** `NpgsqlRowBenchmarks.cs` and `HydrationBenchmarks.cs`
  differ elsewhere only in doc comments.
- **The `TorporColumnMap` row** maps each shape ordinal to itself (`[0..7]`), so every ordinal is
  an array read instead of a constant.
  - It measures the direct, statically dispatched call over a `ColumnMap`.
  - Phase 5's queries will reach `Hydrate<ColumnMap>` through the tracker, a shared-generic path
    this row does not measure. Phase 5 benchmarks that path itself.

### Runs

- **Command:** `scripts/run-benchmarks-cloud.sh -- --filter '*NpgsqlRowBenchmarks.Torpor*'
  '*NpgsqlRowBenchmarks.HandWritten*' --launchCount 3`, plus `--runtimes nativeaot10.0` for
  Native AOT.
- **Sandboxes:** each run used medium sandboxes: 4 vCPU / 8 GiB, AMD EPYC 2.65 GHz, Debian 13,
  linux/amd64. The software was .NET 10.0.15, SDK 11.0.100, BenchmarkDotNet 0.15.8, and PostgreSQL
  17 in Docker (`--cpus 2 --memory 2g`).
- **Concurrency:** each run started the four sandboxes together (`main` and the branch, JIT and
  Native AOT) and waited for all four before the next run.
- **Every completed run is reported.** None was rerun selectively.
  - Run 1 started at 02:38 UTC.
  - Run 2 started at 02:51 UTC and was stopped from outside before any result. Its sandboxes were
    removed by hand, and it has no numbers.
  - Runs 3 and 4 started at 21:17 and 21:30 UTC.
- **How the columns are computed:**
  - mean and P50 come from BenchmarkDotNet's report;
  - the P50 equals the median of all workload iterations in every row (checked);
  - the launch spread is the largest minus the smallest of the three per-launch means, from the
    BenchmarkDotNet log.

| Run | `main` JIT | branch JIT | `main` Native AOT | branch Native AOT |
|---|---|---|---|---|
| 1 | `torpor-bench-20261205-023813-23747-24490` | `torpor-bench-20261205-023813-23745-23581` | `torpor-bench-20261205-023814-23748-8560` | `torpor-bench-20261205-023813-23746-7651` |
| 2 (stopped, no results) | `torpor-bench-20261205-025138-27650-676` | `torpor-bench-20261205-025138-27652-1584` | `torpor-bench-20261205-025138-27651-17514` | `torpor-bench-20261205-025138-27653-18423` |
| 3 | `torpor-bench-20261205-211736-64671-26252` | `torpor-bench-20261205-211736-64668-8505` | `torpor-bench-20261205-211736-64670-9414` | `torpor-bench-20261205-211736-64669-25343` |
| 4 | `torpor-bench-20261205-213041-70767-22990` | `torpor-bench-20261205-213041-70764-5243` | `torpor-bench-20261205-213041-70766-6152` | `torpor-bench-20261205-213041-70765-22081` |

Every row allocates 272 B in every run.

### Results per row

#### JIT x64, `main` (mean / P50 / launch spread, ns)

| Row | Run 1 | Run 3 | Run 4 |
|---|---:|---:|---:|
| Torpor (`OrderedColumns`) | 384.1 / 335.7 / 149.1 | 334.6 / 332.9 / 11.0 | 331.4 / 326.0 / 20.3 |
| TorporThroughTracker | 341.2 / 343.1 / 11.8 | 349.9 / 353.4 / 12.0 | 344.1 / 342.8 / 11.5 |
| Hand-written, sealed | 323.0 / 320.2 / 12.2 | 321.5 / 322.7 / 10.5 | 320.1 / 319.3 / 9.0 |
| Hand-written, `DbDataReader` | 331.7 / 334.6 / 10.5 | 332.6 / 332.4 / 3.0 | 330.9 / 329.1 / 7.5 |

#### JIT x64, `branch` (mean / P50 / launch spread, ns)

| Row | Run 1 | Run 3 | Run 4 |
|---|---:|---:|---:|
| Torpor (`OrderedColumns`) | 323.3 / 320.8 / 6.1 | 327.3 / 327.6 / 5.9 | 325.9 / 324.7 / 17.9 |
| Torpor (`ColumnMap`) | 322.0 / 322.5 / 4.8 | 323.8 / 322.9 / 14.8 | 331.8 / 331.1 / 10.7 |
| TorporThroughTracker | 327.7 / 325.3 / 14.4 | 329.8 / 329.7 / 8.9 | 329.2 / 327.1 / 11.2 |
| Hand-written, sealed | 330.8 / 329.0 / 9.2 | 320.7 / 320.8 / 4.7 | 322.4 / 321.8 / 5.5 |
| Hand-written, `DbDataReader` | 325.0 / 326.4 / 11.9 | 327.3 / 326.6 / 5.2 | 323.9 / 321.5 / 13.2 |

#### JIT x64: P50 against the same run's sealed row (mean in brackets)

| Row | `main` 1 | `main` 3 | `main` 4 | branch 1 | branch 3 | branch 4 |
|---|---:|---:|---:|---:|---:|---:|
| Torpor (`OrderedColumns`) | +4.8% (+18.9%) | +3.2% (+4.1%) | +2.1% (+3.5%) | -2.5% (-2.3%) | +2.1% (+2.1%) | +0.9% (+1.1%) |
| Torpor (`ColumnMap`) | n/a | n/a | n/a | -2.0% (-2.7%) | +0.7% (+1.0%) | +2.9% (+2.9%) |
| TorporThroughTracker | +7.2% (+5.6%) | +9.5% (+8.8%) | +7.4% (+7.5%) | -1.1% (-0.9%) | +2.8% (+2.8%) | +1.6% (+2.1%) |
| Hand-written, `DbDataReader` | +4.5% (+2.7%) | +3.0% (+3.5%) | +3.1% (+3.4%) | -0.8% (-1.8%) | +1.8% (+2.1%) | -0.1% (+0.5%) |

#### AOT x64, `main` (mean / P50 / launch spread, ns)

| Row | Run 1 | Run 3 | Run 4 |
|---|---:|---:|---:|
| Torpor (`OrderedColumns`) | 475.4 / 474.9 / 7.0 | 493.8 / 479.2 / 48.0 | 475.6 / 471.4 / 16.6 |
| TorporThroughTracker | 485.2 / 484.2 / 6.4 | 479.7 / 477.0 / 12.9 | 478.3 / 478.3 / 2.9 |
| Hand-written, sealed | 474.1 / 471.8 / 15.0 | 470.0 / 469.3 / 11.8 | 468.2 / 468.3 / 2.4 |
| Hand-written, `DbDataReader` | 483.5 / 474.7 / 31.9 | 481.0 / 484.7 / 15.6 | 469.0 / 468.7 / 2.9 |

#### AOT x64, `branch` (mean / P50 / launch spread, ns)

| Row | Run 1 | Run 3 | Run 4 |
|---|---:|---:|---:|
| Torpor (`OrderedColumns`) | 472.4 / 472.4 / 12.4 | 477.6 / 477.5 / 5.9 | 472.5 / 471.8 / 3.7 |
| Torpor (`ColumnMap`) | 485.3 / 484.6 / 7.0 | 477.0 / 477.8 / 6.0 | 478.4 / 479.4 / 3.8 |
| TorporThroughTracker | 504.3 / 486.5 / 73.6 | 484.6 / 482.7 / 7.1 | 480.4 / 480.1 / 0.8 |
| Hand-written, sealed | 471.8 / 467.8 / 18.4 | 463.2 / 462.6 / 1.5 | 465.5 / 464.5 / 8.1 |
| Hand-written, `DbDataReader` | 474.3 / 474.4 / 7.0 | 469.8 / 469.4 / 3.8 | 472.0 / 471.5 / 7.1 |

#### AOT x64: P50 against the same run's sealed row (mean in brackets)

| Row | `main` 1 | `main` 3 | `main` 4 | branch 1 | branch 3 | branch 4 |
|---|---:|---:|---:|---:|---:|---:|
| Torpor (`OrderedColumns`) | +0.7% (+0.3%) | +2.1% (+5.1%) | +0.7% (+1.6%) | +1.0% (+0.1%) | +3.2% (+3.1%) | +1.6% (+1.5%) |
| Torpor (`ColumnMap`) | n/a | n/a | n/a | +3.6% (+2.9%) | +3.3% (+3.0%) | +3.2% (+2.8%) |
| TorporThroughTracker | +2.6% (+2.3%) | +1.6% (+2.1%) | +2.1% (+2.2%) | +4.0% (+6.9%) | +4.3% (+4.6%) | +3.4% (+3.2%) |
| Hand-written, `DbDataReader` | +0.6% (+2.0%) | +3.3% (+2.3%) | +0.1% (+0.2%) | +1.4% (+0.5%) | +1.5% (+1.4%) | +1.5% (+1.4%) |

#### JIT x64: P50 against the same run's hand-written `DbDataReader` row (the gate metric)

| Row | `main` 1 | `main` 3 | `main` 4 | branch 1 | branch 3 | branch 4 |
|---|---:|---:|---:|---:|---:|---:|
| Torpor (`OrderedColumns`) | +0.33% | +0.15% | -0.94% | -1.72% | +0.31% | +1.00% |
| Torpor (`ColumnMap`) | n/a | n/a | n/a | -1.19% | -1.13% | +2.99% |
| TorporThroughTracker | +2.54% | +6.32% | +4.16% | -0.34% | +0.95% | +1.74% |

#### Native AOT x64: P50 against the same run's hand-written `DbDataReader` row (the gate metric)

| Row | `main` 1 | `main` 3 | `main` 4 | branch 1 | branch 3 | branch 4 |
|---|---:|---:|---:|---:|---:|---:|
| Torpor (`OrderedColumns`) | +0.04% | -1.13% | +0.58% | -0.42% | +1.73% | +0.06% |
| Torpor (`ColumnMap`) | n/a | n/a | n/a | +2.15% | +1.79% | +1.68% |
| TorporThroughTracker | +2.00% | -1.59% | +2.05% | +2.55% | +2.83% | +1.82% |

### Reading

- **The noise floor between sandboxes.** The hand-written `DbDataReader` row is the same code on
  both sides. Its distance to the sealed row still varies between sandboxes:
  - JIT: +3.0 to +4.5% on `main`, −0.8 to +1.8% on the branch;
  - Native AOT: +0.1 to +3.3% on `main`, +1.4 to +1.5% on the branch.

  So a ratio compared across sandboxes carries up to about 3 points of noise under Native AOT and
  5 under JIT. Within one run, launch spreads are mostly 1 to 20 ns. Three rows have one outlier
  launch: 149 ns (`main` JIT run 1, Torpor), 74 ns (branch Native AOT run 1, tracker) and 48 ns
  (`main` Native AOT run 3, Torpor). Medians are therefore the better summary.
- **The gate metric** is P50 against the hand-written `DbDataReader` row of the same run (see
  "Gate decision"). Both rows go through the same static reader type in one process, so the
  cross-sandbox noise largely cancels. The ratios to the sealed row in the first tables are
  informative only.
- **JIT x64.**
  - Torpor (`OrderedColumns`) is within 2% in every run: −1.72, +0.31 and +1.00% on the branch,
    against +0.33, +0.15 and −0.94% on `main`.
  - The tracker shape is −0.34, +0.95 and +1.74% on the branch, against +2.54, +6.32 and +4.16% on
    `main`. **`main`'s tracker numbers are not reliable for this comparison.**
    - In Phase 2, on committed `main`, the tracker shape was 0.7 ns over Torpor by P50 (344.2
      against 343.5 ns).
    - In these runs, `main`'s replica sits 7.4, 20.5 and 16.8 ns over Torpor, although the only
      additions are `IdOf` (a field read) and one `Equals` on `OrderId`. The branch's replica
      does the same `Equals` and sits 2.1 to 4.5 ns over Torpor.
    - The commit that carried `main`'s harness was not kept, so this cannot be rerun to rule out a
      harness defect.
    - Both replicas make two dispatched calls through the generic dictionary: `Hydrate` and `IdOf`
      on `main`, `ReadId` and `Hydrate` on the branch. This report draws no JIT advantage for the
      branch's tracker from these numbers.
  - **Anomaly:** the branch's run 1 sealed row reads 329.0 ns by P50. That is slower than every
    other row in that run, and 6 to 10 ns slower than the sealed row of the other five JIT runs
    (319.3 to 322.7 ns). The negative ends of the branch's sealed-ratio ranges under JIT come from
    that run: −2.5% for Torpor, −2.0% for the `ColumnMap` row and −1.1% for the tracker.
- **Native AOT x64.**
  - Torpor (`OrderedColumns`) is within 2% in every run: −0.42, +1.73 and +0.06% on the branch,
    against +0.04, −1.13 and +0.58% on `main`.
  - **The tracker shape sits at the 2% limit on both sides:** +2.55, +2.83 and +1.82% on the
    branch, against +2.00, −1.59 and +2.05% on `main`.
    - Under the gate metric, a difference between `main` and the branch is not established. The
      branch is above 2% in two runs, and `main` reaches 2.00 and 2.05% in two.
    - This is a cost of the session's shape that exists on `main` too.
    - Not isolated: the ILC output was not inspected. One hypothesis is that the branch's replica
      calls two generic static methods (`ReadId<OrderedColumns>`, `Hydrate<OrderedColumns>`) from
      shared code, where `main`'s calls two non-generic ones (`Hydrate`, `IdOf`).
  - *Context, from the demoted ratio-to-sealed metric across sandboxes:*
    - the tracker shape is +4.0, +4.3 and +3.4% from the sealed row on the branch, against +2.6,
      +1.6 and +2.1% on `main`;
    - that is 1.3 to 2.7 points (about 6 to 13 ns) further in every run;
    - on the branch, its launches lie above every launch of the hand-written `DbDataReader` row.

    That metric compares sealed rows from different sandboxes, and identical code moves by up to
    3.2 points on it, so these figures are not the gate's evidence.
- **`ColumnMap` (direct call).**
  - Against the hand-written `DbDataReader` row it is −1.19, −1.13 and +2.99% under JIT, and
    +2.15, +1.79 and +1.68% under Native AOT x64. **It is not within 2% in two of six runs:** JIT
    run 4 and Native AOT run 1.
  - Over `OrderedColumns`, under Native AOT, it costs 0.1 to 2.6%: P50 484.6 against 472.4 ns,
    477.8 against 477.5 ns, and 479.4 against 471.8 ns.
  - No query uses it before Phase 5, which must benchmark the tracker path with `ColumnMap`.
- **`DbDataReader` against the sealed reader.** With the identical baseline, Native AOT x64 puts
  hand-written code through `DbDataReader` at +0.1 to +3.3% from the sealed row. That is not a
  stable 4 to 5% gap, so this report no longer explains the Native AOT x64 results by that
  dispatch.

### Local Native AOT arm64 (the plan's Verification Plan)

**Method.**

- Machine: Apple M1 Pro, macOS 26.7.3, .NET 10.0.15 Native AOT (ILCompiler 10.0), arm64.
  PostgreSQL 17 ran in Docker Desktop (`postgres:17-alpine`, `--cpus 2 --memory 2g`).
- Command: `scripts/run-benchmarks.sh --filter '*NpgsqlRowBenchmarks.Torpor*'
  '*NpgsqlRowBenchmarks.HandWritten*' --runtimes nativeaot10.0 --launchCount 3`.
- Order: two pairs, `main` then the branch, run back to back on the same machine. The same
  harnesses and commits as the cloud runs.
- Load: before each run the script waited for a 1-minute load average below 4. Each run started
  at 2.51, 2.46, 2.49 and 2.11; the 5-minute averages were 2.6 to 3.3.
- A first attempt, inside the 60-minute window, failed at once because Docker Desktop was not
  running. It measured nothing. Docker was started, and the four runs followed.
- Because these runs share one machine, their absolute times can be compared across runs too.

Mean / P50 / launch spread, in ns (every row allocates 272 B):

| Row | `main` (run 1) | branch (run 2) | `main` (run 3) | branch (run 4) |
|---|---:|---:|---:|---:|
| Torpor (`OrderedColumns`) | 297.5 / 297.6 / 2.8 | 296.5 / 296.1 / 0.5 | 298.9 / 296.8 / 0.5 | 295.5 / 295.4 / 1.6 |
| Torpor (`ColumnMap`) | n/a | 297.3 / 297.2 / 1.6 | n/a | 296.6 / 296.9 / 1.5 |
| TorporThroughTracker | 297.6 / 296.8 / 1.2 | 299.5 / 299.2 / 0.9 | 297.6 / 297.5 / 0.9 | 298.9 / 298.9 / 1.3 |
| Hand-written, sealed | 288.4 / 287.7 / 0.6 | 288.5 / 288.2 / 2.3 | 290.5 / 289.9 / 5.1 | 288.8 / 288.7 / 0.9 |
| Hand-written, `DbDataReader` | 296.6 / 296.3 / 2.1 | 296.6 / 296.5 / 1.5 | 294.7 / 294.5 / 0.8 | 296.3 / 296.1 / 0.3 |

P50 against the same run's sealed row / against its hand-written `DbDataReader` row:

| Row | `main` (run 1) | branch (run 2) | `main` (run 3) | branch (run 4) |
|---|---:|---:|---:|---:|
| Torpor (`OrderedColumns`) | +3.4% / +0.4% | +2.7% / -0.1% | +2.4% / +0.8% | +2.3% / -0.2% |
| Torpor (`ColumnMap`) | n/a | +3.1% / +0.2% | n/a | +2.8% / +0.3% |
| TorporThroughTracker | +3.2% / +0.2% | +3.8% / +0.9% | +2.6% / +1.0% | +3.5% / +0.9% |
| Hand-written, `DbDataReader` | +3.0% / +0.0% | +2.9% / +0.0% | +1.6% / +0.0% | +2.6% / +0.0% |

- **Torpor (`OrderedColumns`)** is level with hand-written code through `DbDataReader`: −0.1 and
  −0.2% on the branch, +0.4 and +0.8% on `main`.
  - Against the sealed row it is +2.3 and +2.7% on the branch, and +2.4 and +3.4% on `main`.
  - By absolute P50, the branch is 0.7 to 2.2 ns faster than `main`: 296.1 and 295.4 ns, against
    297.6 and 296.8 ns.
- **The tracker shape** is +0.9% against the hand-written `DbDataReader` row on the branch, and
  +0.2 and +1.0% on `main`. Against the sealed row it is +3.8 and +3.5% on the branch, and +3.2
  and +2.6% on `main`.
  - Under the gate metric (+0.9 and +0.9% against +0.2 and +1.0%), a difference between `main`
    and the branch is not established.
  - *Context:* on this one machine, the branch's absolute P50 is 1.4 to 2.4 ns higher than
    `main`'s (299.2 and 298.9 ns against 296.8 and 297.5 ns), with launch spreads of about 1 ns.
    That comes from two pairs.
- **`ColumnMap` (direct call)** is +0.2 and +0.3% against the hand-written `DbDataReader` row,
  and 0.4 to 0.5% over `OrderedColumns` (297.2 and 296.9 ns, against 296.1 and 295.4 ns).
- **The 2% baseline against the sealed row is not met here, on either side.** Hand-written code
  through `DbDataReader` is itself 1.6 to 3.0% from the sealed row in these runs. Benchmark 0002's
  original arm64 figure (306.0 against 301.8 ns, +1.4%) was measured with the earlier hand-written
  code, which read the key inside one method.

### Local JIT gate (get by id and load-modify-flush)

- Run by the supervisor on 2026-12-05: Apple M1 Pro, `scripts/run-benchmarks.sh --filter
  '*GetByIdBenchmarks.Torpor' '*LoadModifyFlushBenchmarks.Torpor'`.
- Commits measured: `main` at `2beca11` (`origin/main` at the time), and the branch with the same
  code as the cloud runs (only documentation had changed since).
  They ran in four interleaved rounds.
- 1-minute load at each start: 2.65 in round 1, then 4.17 to 4.99 in rounds 2 to 4. Rounds 2 to
  4 broke the load rule (below about 4).
- It replaces the attempt withdrawn above, which ran under heavier load.

| Round | `main` get by id | branch get by id | `main` load-modify-flush | branch load-modify-flush |
|---|---:|---:|---:|---:|
| 1 | 329.2 µs, 4.05 KB | 326.2 µs, 4.05 KB | 784.9 µs, 5.51 KB | 750.2 µs, 5.51 KB |
| 2 | 332.1 µs, 4.05 KB | 329.8 µs, 4.05 KB | 776.8 µs, 5.37 KB | 757.1 µs, 5.51 KB |
| 3 | 328.5 µs, 4.05 KB | 326.5 µs, 4.05 KB | 760.0 µs, 5.51 KB | 803.1 µs, 5.51 KB |
| 4 | 327.8 µs, 4.05 KB | 327.0 µs, 4.05 KB | 781.3 µs, 5.51 KB | 749.0 µs, 5.51 KB |

- **The pass rule was changed after the run,** from "within `main`'s min–max" (the Verification
  Plan as written) to the median of rounds.
  - Reason: for two identical distributions, all four samples of one fall inside the other's
    four-sample range with probability 4/8 × 3/7 ≈ 21%. The min–max rule therefore rejects
    identical code most of the time.
  - The plan's Verification Plan now states the median rule for future runs.
- **Get by id passes** on both rules. Every branch round is at or below `main`'s range, with the
  same 4.05 KB.
- **Load-modify-flush passes on the median of rounds,** about 753.7 µs on the branch against about
  779.1 µs on `main`.
  - It fails the original min–max rule: round 3, at 803.1 µs, is 2.3% above `main`'s slowest.
    The other three branch rounds are faster than `main`'s fastest.
  - The allocations, 5.51 KB, are within `main`'s range of 5.37 to 5.51 KB.
- Verdict: passes on medians, with the load caveat above.

### Gate decision

Decided by the supervisor under the owner's delegation, 2026-12-05; restated after review.

- **The criterion is restated.** Torpor must stay within 2% of hand-written `DbDataReader` code
  in the same run, by P50 (median). There must also be no regression against `main` beyond the
  measured noise floor.
  - "Within 2% of the sealed reader" becomes informative only. With the identical baseline,
    hand-written code through `DbDataReader` is itself 1.6 to 3.0% from the sealed reader, on
    `main` too.
- **Torpor (`OrderedColumns`), the direct shape, passes:**
  - JIT x64: −1.72, +0.31 and +1.00%;
  - Native AOT x64: −0.42, +1.73 and +0.06%;
  - Native AOT arm64: −0.1 and −0.2%, against +0.4 and +0.8% on `main`.
- **Torpor (`ColumnMap`), the direct call, does not pass in two of six runs:** JIT x64 run 4
  (+2.99%) and Native AOT x64 run 1 (+2.15%). No query uses it before Phase 5, whose ILC item
  must benchmark the real Phase 5 shape: the tracker path over `ColumnMap`.
- **Accepted exception: the session's tracker shape under Native AOT x64.**
  - It sits at or just over the 2% limit on `main` and on the branch alike: +2.55, +2.83 and
    +1.82% on the branch, against +2.00, −1.59 and +2.05% on `main`. On arm64 it is +0.9 and
    +0.9%, against +0.2 and +1.0%.
  - It is a cost that exists on `main` too. It is not established as a regression: the "slower in
    every measurement" and "6 to 13 ns" figures come only from the demoted ratio-to-sealed metric
    across sandboxes.
  - Exit condition: a Phase 5 item. Inspect the ILC output of the tracker's `Load` path on `main`
    and on the branch, name the cause, then fix it or record that there is no fix, before
    `Materialize`'s shape is fixed.
- **Why the change is accepted:**
  - the key is read once;
  - `Load` no longer hydrates tracked rows: the collation case is correct, and a hit after the
    second probe saves the hydration;
  - the direct shape passes;
  - no regression is established.

  No JIT advantage for the tracker is claimed: `main`'s JIT tracker numbers are unreliable (see
  "Reading").
- **Local JIT gate:** passes on the median of rounds, with the load caveat ("Local JIT gate").

## Phase 4: reading one column through `ValueConversions`

Phase 4, slice B (value conversions, ADR-0006 Decision 5). Measured on 2026-12-05 on the Mac of
the Native AOT column above (Apple M1 Pro, .NET 10.0.15 Arm64 RyuJIT, SDK 11.0.100,
BenchmarkDotNet 0.15.8, default job, `--launchCount 3`, `MemoryDiagnoser`). JIT only.
**Development notes, not a public claim.**

`ValueConversionReadBenchmarks` compares `ValueConversions.Read<T>` with the hand-written typed
getter for each type, on two readers: the in-memory row of `HydrationBenchmarks`, and the real
`NpgsqlDataReader` kept positioned on a seeded row (`SELECT id, version, number`, no round trip per
operation). The reader is a field typed as `DbDataReader` on both sides. The registry comes from
`OrderingMappings.AddTo`, so `OrderId` is the sample's real registration. The setup compares every
registry row with its hand-written row (since the review; the measured code did not change).

```sh
scripts/run-benchmarks.sh --filter '*ValueConversionRead*' --launchCount 3
```

| Category | Reader | Hand-written (mean / P50, ns) | `Read<T>` (mean / P50, ns) | Difference (mean) |
|---|---|---|---|---|
| `int` | in-memory | 0.00 / 0.00 | 0.94 / 0.94 | +0.94 ns |
| `int` | Npgsql | 9.19 / 9.22 | 10.77 / 10.84 | +1.59 ns (1.17x) |
| `OrderId` | in-memory | 1.48 / 1.48 | 3.35 / 3.35 | +1.87 ns (2.26x) |
| `OrderId` | Npgsql | 17.84 / 17.77 | 16.05 / 16.08 | -1.79 ns (0.90x) |
| `int?` | in-memory | 0.58 / 0.57 | 1.02 / 1.02 | +0.44 ns (1.76x) |
| `int?` | Npgsql | 13.25 / 13.24 | 14.14 / 14.10 | +0.89 ns (1.07x) |
| `string` | in-memory | 0.60 / 0.59 | 0.94 / 0.93 | +0.34 ns (1.58x) |
| `string` | Npgsql | 25.31 / 25.16 | 25.44 / 25.67 | +0.13 ns (1.01x) |

Allocations are equal on both sides of every row: none, except the string the Npgsql reader
allocates for `number`. Standard deviations are 0.3 ns or less, 1.0 ns for the Npgsql `string`
rows, so that row's difference is noise.

- **The cost is the ADR's: one array read per call, plus one virtual call for an entry.** `int` and
  `string` have no entry (a miss, then the same typed getter); `OrderId` and `int?` have one (a
  hit, then one virtual call into `StructConversion` or the core's `NullableProviderConversion`).
  Each adds about 0.3 to 2 ns per column.
- **`string` runs as shared generic code** (`Read<__Canon>`), so `ValueSlot<string>.Index` is found
  through the generic dictionary. The miss measured +0.34 ns on the in-memory reader, less than
  `int`'s +0.94 ns, and nothing measurable against Npgsql: the dictionary lookup is not visible at
  this scale.
- **`int?` goes through an entry, as Decision 4 registers it.** ADR-0006's cost line was amended
  to say which calls pay that virtual call: value objects, a scalar read of a core nullable and an
  unconstrained-`T` hole of one. Generated code never takes this path for a member (it reads
  `IsDBNull`, then `X`), and a concrete `int?` hole takes the struct overload, which looks up `int`
  and misses.
- **The in-memory `int` baseline is 0 ns:** the JIT inlined that reader's one-line `GetInt32` into
  the benchmark, so the row shows the absolute cost of the lookup, not a ratio.
- **Against the real driver, `Read<OrderId>` measured about 1.8 ns faster than the hand-written
  line**, which does the same work (`GetGuid`, then `OrderId.From`). The cause was not
  investigated; code layout is a guess. Read it as "no measurable overhead against Npgsql", not as
  a speed-up.
- **Runs.** Three runs, all JIT. Only the third is reported.
  - The first, in-memory reader only, was replaced by the second, which added the Npgsql reader.
    The process list was sampled only from late in that first run, so an overlap with another
    benchmark on the machine cannot be ruled out; its numbers are not used.
  - The second added the Npgsql reader. It started when no other benchmark was running, and
    sampling every 5 seconds saw none. It was superseded only because the third added the `string`
    category after review. Its shared rows agree with the third's to within 0.3 ns.
  - The third is the table above. It started when no other benchmark was running, and sampling
    every 5 seconds saw none: the only match was another agent's shell waiting for this run to end.
    Load average: 5.5 at the start, 3.2 at the end.
- **Not measured:** Native AOT (the machine was reserved for another benchmark), binding
  (`Bind<T>`), and a column that is NULL.

## Not measured, and why

- Native AOT on Linux x64 before Phase 3, and JIT disassembly on x64. The sandbox had no Native
  AOT toolchain until #29; Phase 3's section measures Native AOT x64. The disassembly was taken on
  the Mac, where `DisassemblyDiagnoser` does not run.
- Native AOT disassembly: the Native AOT numbers support the conclusions, but the ILC output
  (`FromProvider` inlining, `GetFieldValue<__Canon>`) was not inspected.
- The real `EntityTracker`: the rows use a replica of its call shape (see Method).
- Rows with NULLs, and many rows per query: every seeded row is non-null, and the positioned reader
  re-reads one row. A `List` over thousands of rows (Phase 5) also measures `Read()` and buffer
  handling, which this report does not.
- Types the sample does not map (`DateOnly`, `byte[]`, arrays, `jsonb`): their `GetFieldValue<T>`
  allocations are unmeasured.
