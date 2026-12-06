# Benchmark 0004: the tracker's Native AOT cost and its query path

Phase 5, slice A, of `plans/query-apis-sql-and-ast.md`. It closes the exit condition of Phase 3's
accepted exception (ADR-0006, Decision 8): name the cause of the Native AOT cost of the tracker's
`Load` path, fix it or record that there is no fix, then benchmark the real Phase 5 shape, the
tracker path over a `ColumnMap` (`Materialize`), against hand-written `DbDataReader` code.

Measured on 2026-12-06. **Development notes, not a public claim.**

**Read this first.**

- **The cause is shared canonical code over `TEntity`, not the generic method instantiation.**
  `EntityTracker<TEntity, TId, TSnapshot, TPersistence>` is compiled once for every reference-type
  entity, as `EntityTracker<__Canon, OrderId, OrderSnapshot, __Canon>`. In that code, every call to
  a static abstract member of `TPersistence` loads a slot of the class's generic dictionary, tests
  it for a fat function pointer and calls through it. The callee cannot be inlined.
  - The slot is precomputed by ILC: two loads and a test per call, no lookup helper. The
    pre-Phase-3 tracker (`Hydrate(reader)`, `IdOf`, `Capture`) has the same three slot calls as
    today's (`ReadId<OrderedColumns>`, `Hydrate<OrderedColumns>`, `Capture`), on arm64 and x64. The
    hypothesis that the generic method instantiation adds a runtime lookup is refuted.
  - Generating the persistence as a struct does not remove the slot: the constrained call goes
    through `IEntityPersistence<__Canon, OrderId, OrderSnapshot>`, which still names the shared
    `TEntity`.
  - Cost, measured on an in-memory reader: 1.9 to 3.9 ns per row on x64 and 0.9 to 2.5 ns on
    arm64, under Native AOT. That is 0.4 to 0.8% of an Npgsql row on x64 (about 470 ns).
- **There is no fix within the current contract.** A contract whose static members do not name
  `TEntity`, implemented by a struct, removes the slot: ILC then calls directly, and a replica
  measures level with exact code. That changes `IEntityPersistence`, the generator and the
  tracker for under 1% of a row, so it is left to the owner (see "Fix").
- **The query path:** see "Results" (filled in by the cloud runs).

## The inspection

### Method

- **Probe.** A small console program, published with `PublishAot=true`, `StripSymbols=false`,
  `IlcGenerateMapFile=true` and `IlcGenerateMstatFile=true`, referencing `src/Torpor` and the
  Ordering sample's persistence. It creates the real tracker through
  `EntityModel<Order, OrderId, OrderSnapshot, OrderPersistence>.CreateTracker` and calls its `Load`
  through the abstract `EntityTracker<Order, OrderId>`, as the session does, behind a branch the
  compiler cannot fold. Its assembly is named `Torpor.Benchmarks` to reach the internals
  (`InternalsVisibleTo`); the probe is not committed.
- **Revisions.** `2beca11` (before Phase 3's slice B: `Hydrate(reader)` then `IdOf`) and `a88a65e`
  (`main`: `ReadId<OrderedColumns>` then `Hydrate<OrderedColumns>`). For `2beca11` the throwaway
  worktree added `InternalsVisibleTo Torpor.Benchmarks` to `Torpor.csproj`, which changes no code.
- **Disassembly.**
  - macOS arm64: `llvm-objdump -d` over the symbol's address range, from `nm -n`.
  - Linux x64: the same probe published on a Docker cloud sandbox (`sbx --cloud create` with
    `scripts/run-benchmarks-cloud.sh`'s image and allow list, TTL 1 h, sandbox
    `torpor-ilc-probe-20261206-*`, removed afterwards), disassembled with GNU `objdump -M intel`.
- **Timing.** The same probe with four replicas of the load, each behind a virtual call, timed with
  a `Stopwatch` loop of 5,000,000 calls per round on the benchmark's `InMemoryOrderReader`, 11
  interleaved rounds, median:
  - *direct*: exact types, no tracker;
  - *exact*: the tracker's body in a non-generic class (`[NoInlining]`);
  - *shared*: the same body in a class generic over `TEntity`, `TId`, `TSnapshot`, `TPersistence`
    (the session's shape);
  - *shared, struct contract*: shared over `TEntity`, but calling a struct that implements an
    interface not naming `TEntity` (`IRows<TId>`: `ReadId<TColumns>`, and `Hydrate<TColumns>`
    returning `object`, cast back with `Unsafe.As`).

### What ILC emits

The shared `Load` on `main`, arm64 (the x64 code has the same structure):

```
ldr  x0,  [x19]          ; the tracker's MethodTable
ldr  x21, [x0, #0x48]    ; its generic dictionary
ldr  x22, [x21, #0x20]   ; slot: ReadId<OrderedColumns>
tbz  w22, #1, direct     ; a fat pointer carries an instantiation argument
...  blr x3 / blr x22    ; indirect call
bl   EntityEntryTable<__Canon, OrderId, OrderSnapshot>.TryFind
ldr  x22, [x21, #0x28]   ; slot: Hydrate<OrderedColumns>, same test and indirect call
ldr  x21, [x21, #0x30]   ; slot: Capture, same test and indirect call
bl   EntityEntryTable<…>.Append
```

- `2beca11`, arm64 and x64: dictionary at `+0x48`, slots `+0x08` (`Hydrate`), `+0x18` (`IdOf`),
  `+0x10` (`Capture`), each with the same test and indirect call.
- `main`, x64: dictionary at `+0x48`, slots `+0x20`, `+0x28`, `+0x30`: `test r13b, 0x2`, then
  `call QWORD PTR [r13-0x2]` or `call r13`.
- With the generator changed to emit `internal readonly struct OrderPersistence` (a throwaway
  experiment), the instantiation becomes `EntityTracker<__Canon, OrderId, OrderSnapshot,
  OrderPersistence>`, and its `Load` still has the three slot calls.
- The *shared, struct contract* replica calls its targets with direct `bl` instructions: no
  dictionary load.

### Timing (median ns per call, Native AOT, in-memory reader)

| Replica | x64, round set 1 | x64, 2 | x64, 3 | arm64 |
|---|---:|---:|---:|---:|
| direct, `OrderedColumns` | 59.60 | 56.02 | 56.07 | 36.82 |
| exact, `OrderedColumns` | 60.07 | 56.75 | 56.45 | 37.19 |
| shared, `OrderedColumns` | 62.44 | 60.58 | 60.30 | 38.40 |
| direct, `ColumnMap` | 56.63 | 56.09 | 56.53 | 35.74 |
| exact, `ColumnMap` | 56.39 | 56.00 | 56.41 | 36.07 |
| shared, `ColumnMap` | 58.80 | 57.92 | 58.48 | 37.01 |
| shared, struct contract, `OrderedColumns` | n/a | n/a | n/a | 37.41 |
| shared, struct contract, `ColumnMap` | n/a | n/a | n/a | 36.39 |

- x64: the cloud sandbox above (AMD EPYC, 4 vCPU). arm64: Apple M1 Pro, 1-minute load 4.6 (a
  development machine, so read the arm64 column as a direction, not a measurement).
- *shared* minus *exact*: x64 +2.4 to +3.9 ns (`OrderedColumns`) and +1.9 to +2.4 ns
  (`ColumnMap`); arm64 +1.2 and +0.9 ns in this round set, +0.9 to +2.5 ns over the three local
  round sets taken (the table shows the last).
- *exact* minus *direct* (the virtual call and the frame of a method that is not inlined): −0.2 to
  +0.7 ns.
- The *struct contract* replica sits within 0.4 ns of *exact*.

### Reading

- The tracker's cost under Native AOT is the shared code: every call from the tracker into the
  generated persistence is an indirect call through a dictionary slot, and `ReadId`, which the
  direct shape inlines, stays a call. Phase 3's tracker replica sat 1 to 2 points above the direct
  row on x64; the shared code accounts for 0.4 to 0.8 points of that, and the rest is within the
  noise floor Phase 3 measured (up to about 1.5 points between runs of identical code).
- It exists on `main` and before Phase 3 alike, with the same number of slot calls, which matches
  Phase 3's finding that no regression is established.
- `Materialize` has the same structure (`ReadId<ColumnMap>`, `TryFind`, `Hydrate<ColumnMap>`,
  `Capture`, `Append`), checked in its disassembly, so a query pays the same per row.

### Fix

None within the current contract. The options, none adopted:

- **A contract that does not name `TEntity`, implemented by a struct.** It removes the slot
  (measured above). It changes the public `IEntityPersistence` (a break), makes the generator emit
  a struct, and returns the entity as `object` or through a second interface. Worth under 1% of an
  Npgsql row; an API redesign, so it waits for the owner.
- **A generated, non-generic tracker per entity.** Exact code, so the calls are direct and
  inlinable, but it moves session internals into generated code. Rejected for the same gain.
- **Generating the persistence as a struct alone.** Measured above: it changes nothing.
