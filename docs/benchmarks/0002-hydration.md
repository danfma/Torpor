# Benchmark 0002: the hydration gap to hand-written code

Phase 2, item 6, of `plans/query-apis-sql-and-ast.md`. Benchmark 0001 measured the generated
`OrderPersistence.Hydrate` at 22.2 ns against 13.3 ns for hand-written typed getters on an
in-memory reader, and guessed that shared generic code was the cause. This report finds the actual
cause, re-measures the gap under JIT and Native AOT, adds a benchmark against the real Npgsql
reader, and records what each getter allocates. Measured on 2026-12-04. **Development notes, not
a public claim.**

**Read this first.**

- **There is no hydration gap in Torpor's code.** The 9 ns came from the benchmark: the hand-written
  rows called the getters on the sealed `InMemoryOrderReader`, and Torpor's generated code
  receives a `DbDataReader`. Through the sealed type, the JIT and ILC call that reader's tiny
  getters directly and inline them, with no type guard and no generic virtual dispatch; a real
  driver's getters are too large for that to matter. Hand-written code through `DbDataReader` is
  as slow as Torpor: 20.4 against 21.5 ns (JIT) and 35.2 against 35.1 ns (Native AOT).
- **The shared-generics guess is wrong.** Calling the converters directly instead of through
  `FromProvider<TConverter, …>`, or calling `Hydrate` directly instead of through the generic
  wrapper, changes nothing measurable (JIT: 21.2 to 21.4 ns for every variant). The JIT
  disassembly shows why: every `FromProvider` call is inlined.
- **Against the real driver, Torpor ties with hand-written code on the sealed `NpgsqlDataReader`:**
  226.5 against 227.6 ns per row under JIT, and 298.5 against 292.9 ns (+1.9%) under Native AOT.
- **`GetFieldValue<T>` allocates nothing** for the value types Torpor reads (`Guid`, `int`,
  `decimal`, `DateTimeOffset`). A `string` allocates the string itself (48 B for an 11-character
  value), whichever getter reads it.
- **No generator change.** Nothing cheap is left to fix. The only remaining cost is that the reader
  is a `DbDataReader` (virtual calls, plus one generic virtual call per `GetFieldValue<T>` column).
  Under Native AOT it is worth up to about 6 ns per row against Npgsql. The proposal for Phase 3 is
  at the end of this report.

## Environment

Same host as benchmark 0001: Apple M1 Pro, 10 cores, 16 GB, macOS 26.7.3 (25G342); SDK 11.0.100,
.NET 10.0.15 (Arm64 RyuJIT) and Native AOT with ILCompiler 10.0; BenchmarkDotNet 0.15.8 with
`MemoryDiagnoser` and the default job, with **one launch** except where a table says otherwise. PostgreSQL 17.11
(`postgres:17-alpine`) in one container with `--cpus 2 --memory 2g`, Docker Desktop server
29.10.1 (6 CPUs, 3.8 GiB VM), Npgsql 11.0.0. The host was not idle: its load average was 3 to 5
during the runs. Standard deviations stayed under 3 ns, so the ratios below are stable, but the
absolute numbers are this machine's on this afternoon.

## Method

1. **Disassembly.** `[DisassemblyDiagnoser]` refuses to run on macOS ("Only Windows and Linux are
   supported"), so the JIT printed the code: `DOTNET_JitDisasm='*Hydrate*'` and
   `DOTNET_JitStdOutFile`, set on a BenchmarkDotNet run, whose benchmark process inherits them.
   That captures the Tier1 code (with dynamic PGO) that BenchmarkDotNet measures.
2. **Variants of hand-written code, one factor each.** A throwaway BenchmarkDotNet project, not
   committed. It had a copy of the in-memory reader, and a verbatim copy of the generated `Hydrate`
   body (the "replica"), taken from `obj/…/OrderMapping.g.cs`, with its own `[UnsafeAccessor]`s.
   Its variants:
   - the replica called directly, through a shared generic wrapper (class type argument, as
     `EntityTracker` calls it) and through a struct type argument (fully specialized);
   - the replica with the converters called directly instead of through `FromProvider`;
   - the replica and the hand-written code, each through `DbDataReader` and through the sealed
     reader type;
   - the replica reading `placed_at` with `GetDateTime` instead of `GetFieldValue<DateTimeOffset>`,
     which removes the one generic virtual call;
   - the hydrate in ADR-0006's shape, `Hydrate<TColumns>(reader, columns, id)` with an
     `OrderedColumns` struct, called directly and through a shared wrapper.
3. **The committed benchmarks, re-run.** `HydrationBenchmarks` (in-memory reader) gained a row
   with the hand-written getters through `DbDataReader`. Dapper's row parser now has its own
   setup, so the other rows also run under Native AOT. The new `NpgsqlRowBenchmarks` runs one
   query in its setup and keeps the real `NpgsqlDataReader` positioned on the row. The default,
   non-sequential behaviour lets every column be read again, so each operation measures getters
   and hydration against the driver with no round trip. It also has one row per getter, for the
   allocations.

```sh
scripts/run-benchmarks.sh --filter '*HydrationBenchmarks*' '*NpgsqlRowBenchmarks*' \
  --artifacts artifacts/benchmarks/hydration-gap-jit
scripts/run-benchmarks.sh --filter '*HydrationBenchmarks.Torpor' '*HydrationBenchmarks.HandWritten*' \
  '*NpgsqlRowBenchmarks*' --runtimes nativeaot10.0 --artifacts artifacts/benchmarks/hydration-gap-aot
```

## The cause

### Evidence 1: the gap follows the reader's static type, not the code

Throwaway project, JIT, one invocation:

| Variant | Mean | P50 | P95 | Allocated |
|---|---:|---:|---:|---:|
| Generated `Hydrate` (through the generic wrapper, `DbDataReader`) | 21.18 ns | 21.17 ns | 21.30 ns | 104 B |
| Hand-written, `DbDataReader` | 21.37 ns | 21.32 ns | 21.58 ns | 104 B |
| Hand-written, sealed `InMemoryOrderReader` | 13.20 ns | 13.19 ns | 13.31 ns | 104 B |
| Replica of the generated body, sealed `InMemoryOrderReader` | 13.70 ns | 13.62 ns | 14.17 ns | 104 B |

The generated body, retyped to take the sealed reader, runs as fast as the hand-written code; the
hand-written code, given a `DbDataReader`, runs as slow as Torpor.

### Evidence 2: the shared generics cost nothing

Same project, a separate JIT invocation (all through `DbDataReader`):

| Variant | Mean | P50 | P95 |
|---|---:|---:|---:|
| Replica, called directly | 21.38 ns | 21.37 ns | 21.49 ns |
| Replica, converters called directly (no `FromProvider`) | 21.30 ns | 21.27 ns | 21.40 ns |
| Replica, through a shared generic wrapper (class type argument) | 21.22 ns | 21.20 ns | 21.41 ns |
| Replica, through a struct type argument (fully specialized) | 21.19 ns | 21.19 ns | 21.26 ns |
| Direct converters, through a shared generic wrapper | 21.23 ns | 21.23 ns | 21.32 ns |

The Tier1 code of the generated `Hydrate` is consistent with this. `FromProvider<…>` is
instantiated as shared code (`FromProvider[System.__Canon, OrderId, Guid]`), but the only JIT
helpers in `Hydrate`'s code are allocation (2), write barriers (3), one throw and the generic
virtual dispatch below. There is no runtime generic-dictionary lookup, because at each call site
the JIT knows the exact type arguments. Part of the conversions is inlined: the whitespace check
and `Trim` of `OrderNumber.From` appear in `Hydrate` itself. The disassembly prints call targets as
addresses, so it does not say which of the other calls remain. The timing table settles it either
way. `Hydrate` itself is not generic, and the wrapper's one shared call per row costs less than
the noise.

The same variants under Native AOT agree (21.9 to 22.8 ns, generated 22.07 ns against hand-written
on the sealed type 22.13 ns), with a caveat. That program had only one `DbDataReader` subclass, so
ILC devirtualized every getter (a virtual `GetInt32` measured 0.06 ns). A real application has
several, and the committed benchmark below shows the virtual calls again.

### Evidence 3: what `DbDataReader` costs

In the generated `Hydrate`'s Tier1 code, dynamic PGO guards each non-generic getter with a type
check against `InMemoryOrderReader` and inlines the fast path (guarded devirtualization). The one
call it cannot treat that way is `GetFieldValue<DateTimeOffset>`, a generic virtual method: it
goes through `CORINFO_HELP_VIRTUAL_FUNC_PTR` and an indirect call on every row. Isolated:

| Call | JIT mean | Native AOT mean |
|---|---:|---:|
| `GetFieldValue<DateTimeOffset>` through `DbDataReader` (generic virtual) | 2.24 ns | 2.32 ns |
| The same on the sealed type | 0.00 ns (inlined) | 0.55 ns |
| Replica through `DbDataReader`, `GetDateTime` instead of `GetFieldValue<DateTimeOffset>` | 18.82 ns (−2.5 ns) | 21.12 ns (−0.9 ns) |

The Native AOT column comes from the throwaway program, whose single `DbDataReader` subclass let
ILC devirtualize the getters (see Evidence 2).

The rest of the JIT gap (18.8 against 13.7 ns) is, by inference (not isolated), the type guards
plus what inlining through the sealed type can fold: the status column reads the literal
`"placed"`, for example, which lets the converter's `switch` fold too. A real driver's getters are
too large to inline, so that part does not exist outside this benchmark.

## Re-measured: the committed benchmarks

### In-memory reader (`HydrationBenchmarks`)

The JIT column comes from one run (`hydration-gap-jit`). The Native AOT column comes from a second
run (`hydration-gap-aot-inmemory`): in the first Native AOT run these rows failed in their setup,
because Dapper's row parser emits IL. The fix gave Dapper its own setup. Within each column the
numbers are from the same run:

| Method | JIT mean | JIT P50 / P95 | Native AOT mean | Native AOT P50 / P95 | Allocated |
|---|---:|---:|---:|---:|---:|
| Torpor generated `Hydrate` | 21.53 ns | 21.33 / 22.59 ns | 35.10 ns | 34.99 / 35.46 ns | 104 B |
| Hand-written, typed getters, sealed reader | 13.09 ns | 13.07 / 13.56 ns | 21.86 ns | 21.79 / 22.25 ns | 104 B |
| Hand-written, typed getters, `DbDataReader` (new) | 20.44 ns | 20.43 / 20.55 ns | 35.17 ns | 35.13 / 35.34 ns | 104 B |
| Hand-written, `GetFieldValue<T>`, sealed reader | 13.79 ns | 13.67 / 14.19 ns | 37.23 ns | 37.24 / 37.35 ns | 104 B |
| Dapper row parser, then the same restoration (JIT only) | 68.27 ns | 67.69 / 70.32 ns | n/a | n/a | 320 B |

Against hand-written code through the same `DbDataReader`, Torpor is 1.1 ns slower under JIT and
level under Native AOT. Benchmark 0001's 22.20 ns for Torpor and 13.26 ns for the sealed rows are
reproduced within 0.7 ns.

### Real Npgsql reader (`NpgsqlRowBenchmarks`)

One seeded row (every column non-null), the reader positioned once:

| Method | JIT mean | JIT P50 / P95 | Native AOT mean | Native AOT P50 / P95 | Allocated |
|---|---:|---:|---:|---:|---:|
| Torpor generated `Hydrate` (`DbDataReader`) | 226.5 ns | 226.6 / 228.1 ns | 298.5 ns | 298.5 / 300.1 ns | 272 B |
| Hand-written, sealed `NpgsqlDataReader` | 227.6 ns | 227.7 / 230.2 ns | 292.9 ns | 293.0 / 294.1 ns | 272 B |
| Hand-written, `DbDataReader` | 236.7 ns | 235.5 / 242.4 ns | 299.6 ns | 299.7 / 300.7 ns | 272 B |

Under JIT, Torpor ties with the sealed reader. Dynamic PGO devirtualizes the getters, and they are
too large to inline either way. Under Native AOT the sealed type saves 5.6 to 6.7 ns per row
(about 2%), the cost of virtual dispatch. Both are invisible next to a 300 µs round trip. The
272 B are the entity (104 B) and the four strings the driver decodes (168 B); the in-memory reader
returns literals, hence its 104 B.

**Run-to-run check.** The three hydration rows ran again under JIT with `--launchCount 3`
(`hydration-gap-jit-launch3`), on a busier host (load average up to 25): Torpor 239.3 ns (P50 /
P95 238.3 / 246.8 ns), hand-written on `NpgsqlDataReader` 238.8 ns (239.0 / 240.7 ns), and on
`DbDataReader` 245.4 ns (246.0 / 248.4 ns), at 272 B each. The absolute numbers moved up by about
5%. The order of the rows did not change: Torpor stays within 0.5 ns of the sealed reader. The recorded Native AOT command
(below Method), re-run as a single invocation (`hydration-gap-aot-combined`, load average about
10), also ran every row. It gave Torpor 36.20 ns against 22.94 ns sealed and 37.11 ns
`DbDataReader` (in-memory), and 315.9 / 311.2 / 316.8 ns on the real reader. The order of the rows
is the same, and the absolute numbers are 3 to 6% higher than in the tables.

### `GetFieldValue<T>` allocations through the real driver

Each getter called through `DbDataReader` on the positioned row:

| Column (PostgreSQL type) | Getter | JIT mean | Native AOT mean | Allocated |
|---|---|---:|---:|---:|
| `id` (`uuid`) | `GetGuid` | 17.36 ns | 17.11 ns | 0 B |
| `id` (`uuid`) | `GetFieldValue<Guid>` | 17.04 ns | 18.17 ns | 0 B |
| `number` (`text`) | `GetString` | 24.53 ns | 36.97 ns | 48 B |
| `number` (`text`) | `GetFieldValue<string>` | 29.15 ns | 39.64 ns | 48 B |
| `notes` (`text`) | `IsDBNull` | 3.69 ns | 4.09 ns | 0 B |
| `placed_at` (`timestamptz`) | `GetDateTime` | 12.72 ns | 13.40 ns | 0 B |
| `placed_at` (`timestamptz`) | `GetFieldValue<DateTimeOffset>` | 12.68 ns | 16.77 ns | 0 B |
| `version` (`integer`) | `GetInt32` | 10.02 ns | 12.41 ns | 0 B |
| `version` (`integer`) | `GetFieldValue<int>` | 11.00 ns | 13.44 ns | 0 B |
| `total_amount` (`numeric`) | `GetDecimal` | 49.96 ns | 48.01 ns | 0 B |
| `total_amount` (`numeric`) | `GetFieldValue<decimal>` | 48.40 ns | 49.05 ns | 0 B |

`GetFieldValue<T>` neither boxes nor allocates for the value types Torpor reads. The 48 B per
`string` is the string itself: an 11-character value, the same with either getter. The typed
getters and `GetFieldValue<T>` cost about the same (0.3 to 4.6 ns apart), so the generator's choice
between them (ADR-0004, Decision 2) does not need to change.

## What was fixed

- **No generator change.** Nothing cheap is left: the generated code is as fast as hand-written code
  that sees the same `DbDataReader`. Removing `FromProvider` saved nothing, and the generic
  virtual `GetFieldValue<T>` cannot be avoided for types `DbDataReader` has no typed getter for
  (`DateTimeOffset`).
- **The benchmark.** `HydrationBenchmarks` now has a provider-neutral baseline, and its Torpor row
  passes the reader typed as `DbDataReader`, as before. Its Native AOT rows run, and the new
  `NpgsqlRowBenchmarks` measures hydration against the real driver.

## Carry-over to ADR-0006's `Hydrate<TColumns>` (Phase 3)

- **Carries over.** The reader stays a `DbDataReader`, so dispatch through it remains: virtual
  getters, and a generic virtual `GetFieldValue<T>` for types without a typed getter. Its cost in
  the new shape was not re-measured against the real driver. `FromProvider` stays free
  inside a method specialized for a struct `TColumns`. Calling `Hydrate<OrderedColumns>` from
  shared code (the `EntityTracker` wrapper) cost nothing measurable in the throwaway project:
  26.87 ns through the shared wrapper against 27.66 ns direct (JIT), and 20.72 against 20.81 ns
  (Native AOT).
- **ADR-0006's claim, qualified.** Decision 8 says that with `OrderedColumns`, "after
  specialization get-by-id reads the same constant ordinals as today", and that specialization
  "leaves no runtime cost to measure". The ordinals do fold to constants after inlining. But the
  JIT decides whether to inline a getter before that, and on the in-memory reader it decides
  differently, so the claim held under Native AOT and not under JIT here (next item). Whether it
  holds against the real driver is for Phase 3 to measure.
- **A trap for Phase 3's measurement.** On the in-memory reader under JIT, the `Hydrate<TColumns>`
  replica took 26.5 to 27.7 ns, 5 ns more than today's shape, although it does not read or convert
  the key. Its ordinals arrive through `columns[i]`, so the inliner no longer sees literal
  ordinals and keeps `GetString` as a call. Under Native AOT it was 2 ns faster (20.8 against
  22.8 ns). It is the same in-memory-reader artifact as above. Phase 3 should judge the new shape
  on `NpgsqlRowBenchmarks` (real driver), not on `HydrationBenchmarks`.

## Proposal for Phase 3 (not adopted)

The one cost left is dispatch through `DbDataReader`: up to about 6 ns per row under Native AOT
against Npgsql, and nothing under JIT. To remove it, the hydrate would take the adapter's reader
as a struct type argument, for example
`Hydrate<TReader, TColumns>(TReader reader, TColumns columns, TId id) where TReader : struct, IRowReader`,
with `Torpor.Npgsql` providing `NpgsqlRowReader` over the sealed `NpgsqlDataReader`. Under
Native AOT a class type argument would not do: ILC compiles it as shared code and cannot
devirtualize the getters there. (The JIT's dynamic PGO already guards and devirtualizes them,
which is why JIT has nothing left to gain.) Struct specialization makes every getter a direct
call. It costs:

- a provider-level reader port in the core contract;
- one hydrate instantiation per adapter and per `TColumns`;
- a binary break in generated code;
- carrying `TReader` up to the tracker. `Session` calls `EntityTracker<TEntity, TId>.Load(DbDataReader)`
  through an abstract override. A struct reader needs either a generic virtual `Load<TReader>`,
  which brings back the dispatch the change removes, or one tracker instantiated per provider and
  entity, composed by the adapter, which moves the composition of the session into the adapter.

**Recommendation: do not adopt it** unless a hydration-bound workload (thousands of rows per query
under Native AOT) shows the 2% in a profile. Keep `DbDataReader` in ADR-0006's shape.

## Not measured, and why

- Linux and x64: the throwaway disassembly is Arm64 only, and `DisassemblyDiagnoser` does not run on
  macOS. The cloud re-measure of the 10–12 ns calibration gap is deferred to the next published
  cloud run (`scripts/run-benchmarks-cloud.sh`), which will include both hydration classes.
- Native AOT disassembly: the Native AOT numbers support the conclusions, but the ILC output was not
  inspected.
- Rows with NULLs, and many rows per query: every seeded row is non-null, and the positioned reader
  re-reads one row. A `List` over thousands of rows (Phase 5) also measures `Read()` and buffer
  handling, which this report does not.
- Types the sample does not map (`DateOnly`, `byte[]`, arrays, `jsonb`): their `GetFieldValue<T>`
  allocations are unmeasured.
