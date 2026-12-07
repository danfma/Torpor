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
- **Gate decision (supervisor, under the owner's delegation, 2026-12-06).** A tracked query must
  probe an identity map, so the query path is judged against `HandWrittenTracked`: the same
  hand-written `DbDataReader` hydration plus a `Dictionary<OrderId, Order>` lookup of the key. Pass:
  ≤2% on P50 against it in the same run, and no regression against `main` beyond the noise floor.
  Since `6db724f` both identity maps hold the same 16 seeded orders in every BenchmarkDotNet
  process; before it, each process built its own random keys. The hand-written row reads at
  constant ordinals, where `TorporMaterialize` reads through a `ColumnMap` (accepted).
- **Verdict (`6db724f`, branch only, two runs each): an accepted exception, not a pass.** Native
  AOT misses in both runs (+2.59 and +2.66%, about 13 ns); JIT passes in both (+1.27 and −1.60%).
- **What the deterministic runs support (Native AOT x64).** Torpor's probe (the `TorporMaterialize`
  row minus the `ColumnMap` row) costs 31.1 and 29.4 ns, against 24.2 and 17.2 ns for the
  hand-written probe (the tracked row minus the `DbDataReader` row): 7 to 12 ns more. The
  `ColumnMap` row sits 6.1 and 1.0 ns above constant-ordinal hand-written code. So most of the
  residual sits in Torpor's probe path; why it costs more than a plain `Dictionary` probe is not
  isolated (the x64 disassembly of the probe was not inspected).
- **The probe change of `a98d91b` is not shown to reduce the cost.** It made `Materialize` probe
  with `TryFindIndex`, which ILC inlines into a direct `Dictionary<OrderId, int>.TryGetValue` call
  (checked on arm64 only). Torpor's probe, per run set, by P50:

  | Run set | Native AOT, Torpor | Native AOT, hand-written | JIT, Torpor | JIT, hand-written |
  |---|---:|---:|---:|---:|
  | before `a98d91b` (random keys) | 25.7, 29.1 | 12.2, 12.0 | 17.0, 17.5 | 15.2, 25.6 |
  | `a98d91b` (random keys per process) | 25.0, 20.0 | 22.5, 25.7 | 22.1, 31.6 | 23.9, 13.1 |
  | `6db724f` (same seeded keys) | 31.1, 29.4 | 24.2, 17.2 | −16.6 (outlier), 27.9 | 19.4, 9.3 |

  The JIT run 1 `ColumnMap` row of `6db724f` has an outlier launch (spread 59.1 ns), which makes
  that difference negative.
- **The canonical overhead is not what decides the gate.** The path without the probe had no
  residual (diagnostic run, −0.65% Native AOT). For the `ColumnMap` shape the overhead is at most
  about 2 ns per row (x64 *shared* minus *exact*: 1.9 to 2.4 ns). The only fix is a contract whose
  static members do not name `TEntity`, implemented by a struct; that removal was measured on
  arm64 only (x64: n/a). It changes `IEntityPersistence`, the generator and the tracker, so it is
  left to the owner (see "Fix").
- **Exit condition:** slice B's `ColumnMap` variant of the baseline and its investigation of the
  probe path.
- **Before the decision**, against plain hand-written `DbDataReader` code, the query path failed
  in all twelve runs (+2.9 to +8.8% on the branch, +5.6 to +11.2% on `main`).
- **No regression against `main`** is established only for the three runs that compared both:
  every row was the same code on both sides there. The later runs are branch only, by decision,
  and `a98d91b` and `6db724f` changed `Materialize` and its replica, so no same-code claim covers
  them.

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
- `Materialize` has the same slot calls (`ReadId<ColumnMap>`, `Hydrate<ColumnMap>`, `Capture`),
  checked in its disassembly. Until `a98d91b` it also called the canonical
  `EntityEntryTable<__Canon, …>.TryFind`, not inlined; since then its probe is an inlined
  `TryFindIndex` and a direct call to `Dictionary<OrderId, int>.TryGetValue`.

### Fix

None within the current contract. The options, none adopted:

- **A contract that does not name `TEntity`, implemented by a struct.** It removes the slot
  (measured above). It changes the public `IEntityPersistence` (a break), makes the generator emit
  a struct, and returns the entity as `object` or through a second interface. Benefit: at most
  about 2 ns per row for the query path's `ColumnMap` shape (the canonical overhead); the removal
  itself was measured on arm64 only (x64: n/a). An API redesign, so it waits for the owner.
- **A generated, non-generic tracker per entity.** Exact code, so the calls are direct and
  inlinable, but it moves session internals into generated code. Rejected for the same gain.
- **Generating the persistence as a struct alone.** Measured above: it changes nothing.

## The query path: `Materialize` over a `ColumnMap`

### Harness

- **New row, `NpgsqlRowBenchmarks.TorporMaterialize`.** A virtual, non-generic
  `Materialize(DbDataReader, ColumnMap)` on the abstract tracker replica, whose shared generic
  override calls `ReadId<ColumnMap>`, probes a real `EntityEntryTable` holding 16 other orders
  (`NewOrders.Create(16)`) and misses, then calls `Hydrate<ColumnMap>`.
  - It is a replica, like `TorporThroughTracker`: the real `Materialize` tracks the row, so a
    second call on the same positioned row would be a hit and hydrate nothing. The replica leaves
    out `Capture` and adding the entry.
  - Its hot path matches the real `Materialize`'s, checked in their Native AOT disassembly
    (arm64): the same dictionary slot for `ReadId<ColumnMap>`, the same
    `EntityEntryTable<__Canon, OrderId, OrderSnapshot>.TryFind`, the same slot for
    `Hydrate<ColumnMap>`; the real method then calls `Capture` and `Append`.
- **`main` and the branch run one harness.** `main` ran from `2bb420f`, an unpublished commit on
  top of `main` (`a88a65e`) that is the branch's harness commit (`70c0b34`) cherry-picked without
  change. The replica uses only types `main` already has (`ColumnMap`, `EntityEntryTable`), so
  every row is the same code on both sides.
- **Command:** `scripts/run-benchmarks-cloud.sh -- --filter '*NpgsqlRowBenchmarks.Torpor*'
  '*NpgsqlRowBenchmarks.HandWritten*' --launchCount 3`, plus `--runtimes nativeaot10.0`.
- **Runs:** three, decided before the first result, each starting the four sandboxes together
  (`main` and the branch, JIT and Native AOT) and waiting for all four. Every run is reported; none
  was rerun. Sandboxes: medium, 4 vCPU / 8 GiB, AMD EPYC, Debian 13, linux/amd64; .NET 10, SDK
  11.0.100, BenchmarkDotNet 0.15.8, PostgreSQL 17 in Docker. The branch side of runs 2 and 3
  archived `223cda5`, which adds only documentation to `70c0b34`.
- Mean and P50 come from BenchmarkDotNet's full report; the launch spread is the largest minus the
  smallest per-launch mean of the workload iterations. Every row allocates 272 B in every run.


#### JIT x64, `main` (mean / P50 / launch spread, ns)

| Row | Run 1 | Run 2 | Run 3 |
|---|---:|---:|---:|
| Torpor (`OrderedColumns`) | 339.2 / 335.9 / 18.1 | 328.1 / 327.7 / 4.9 | 323.5 / 323.9 / 2.3 |
| Torpor (`ColumnMap`) | 325.7 / 325.9 / 2.2 | 333.5 / 330.9 / 19.5 | 332.6 / 331.6 / 14.0 |
| TorporThroughTracker | 330.2 / 330.2 / 2.5 | 330.2 / 329.6 / 5.7 | 332.9 / 335.0 / 19.3 |
| **TorporMaterialize** | 365.4 / 365.1 / 8.2 | 347.3 / 346.8 / 9.8 | 356.5 / 348.4 / 25.3 |
| Hand-written, sealed | 324.0 / 324.8 / 11.7 | 337.7 / 323.8 / 48.7 | 324.5 / 323.4 / 2.7 |
| Hand-written, `DbDataReader` | 331.2 / 328.3 / 15.4 | 324.4 / 325.5 / 7.1 | 330.3 / 330.0 / 10.5 |

#### JIT x64, `branch` (mean / P50 / launch spread, ns)

| Row | Run 1 | Run 2 | Run 3 |
|---|---:|---:|---:|
| Torpor (`OrderedColumns`) | 334.2 / 332.6 / 7.6 | 339.9 / 339.1 / 13.3 | 334.4 / 331.3 / 13.7 |
| Torpor (`ColumnMap`) | 330.0 / 329.4 / 8.4 | 325.7 / 321.9 / 16.0 | 325.8 / 325.1 / 4.7 |
| TorporThroughTracker | 327.0 / 330.4 / 14.1 | 330.3 / 329.6 / 11.9 | 333.4 / 329.0 / 18.8 |
| **TorporMaterialize** | 356.7 / 355.1 / 24.0 | 362.6 / 360.8 / 32.0 | 346.7 / 345.4 / 17.6 |
| Hand-written, sealed | 321.6 / 314.0 / 25.9 | 340.5 / 339.3 / 6.0 | 323.9 / 313.7 / 33.2 |
| Hand-written, `DbDataReader` | 326.6 / 326.5 / 1.3 | 339.3 / 338.5 / 6.0 | 326.6 / 326.1 / 13.4 |

#### JIT x64: P50 against the same run's hand-written `DbDataReader` row (the gate metric)

| Row | `main` 1 | `main` 2 | `main` 3 | branch 1 | branch 2 | branch 3 |
|---|---:|---:|---:|---:|---:|---:|
| Torpor (`OrderedColumns`) | +2.31% | +0.68% | -1.85% | +1.84% | +0.18% | +1.60% |
| Torpor (`ColumnMap`) | -0.74% | +1.66% | +0.49% | +0.87% | -4.91% | -0.29% |
| TorporThroughTracker | +0.60% | +1.26% | +1.51% | +1.19% | -2.62% | +0.90% |
| **TorporMaterialize** | +11.23% | +6.54% | +5.55% | +8.75% | +6.57% | +5.91% |
| Hand-written, sealed | -1.05% | -0.53% | -2.01% | -3.84% | +0.24% | -3.80% |

#### Native AOT x64, `main` (mean / P50 / launch spread, ns)

| Row | Run 1 | Run 2 | Run 3 |
|---|---:|---:|---:|
| Torpor (`OrderedColumns`) | 502.6 / 500.8 / 21.5 | 498.1 / 490.3 / 35.6 | 490.5 / 490.6 / 4.3 |
| Torpor (`ColumnMap`) | 502.5 / 502.8 / 12.8 | 495.7 / 495.2 / 3.9 | 510.4 / 510.0 / 5.6 |
| TorporThroughTracker | 495.2 / 494.1 / 4.4 | 502.4 / 502.3 / 8.0 | 509.4 / 509.4 / 12.9 |
| **TorporMaterialize** | 524.4 / 523.9 / 12.3 | 516.0 / 512.1 / 14.9 | 527.6 / 527.5 / 6.8 |
| Hand-written, sealed | 469.3 / 468.3 / 4.6 | 467.7 / 465.8 / 8.5 | 481.5 / 479.8 / 8.7 |
| Hand-written, `DbDataReader` | 482.5 / 482.0 / 17.8 | 473.3 / 472.3 / 7.7 | 511.7 / 484.3 / 91.6 |

#### Native AOT x64, `branch` (mean / P50 / launch spread, ns)

| Row | Run 1 | Run 2 | Run 3 |
|---|---:|---:|---:|
| Torpor (`OrderedColumns`) | 500.9 / 497.5 / 15.0 | 504.2 / 503.1 / 9.7 | 503.1 / 502.2 / 7.7 |
| Torpor (`ColumnMap`) | 501.6 / 499.5 / 6.5 | 505.4 / 505.4 / 4.7 | 514.9 / 514.3 / 5.4 |
| TorporThroughTracker | 507.6 / 506.7 / 3.3 | 514.2 / 512.2 / 11.8 | 513.0 / 506.1 / 20.8 |
| **TorporMaterialize** | 531.4 / 522.6 / 53.7 | 520.4 / 517.2 / 12.1 | 521.5 / 512.7 / 35.9 |
| Hand-written, sealed | 490.8 / 490.3 / 7.9 | 495.6 / 496.7 / 3.3 | 497.6 / 497.3 / 18.6 |
| Hand-written, `DbDataReader` | 494.8 / 494.1 / 5.3 | 493.1 / 492.7 / 2.7 | 498.6 / 498.2 / 6.8 |

#### Native AOT x64: P50 against the same run's hand-written `DbDataReader` row (the gate metric)

| Row | `main` 1 | `main` 2 | `main` 3 | branch 1 | branch 2 | branch 3 |
|---|---:|---:|---:|---:|---:|---:|
| Torpor (`OrderedColumns`) | +3.91% | +3.81% | +1.29% | +0.68% | +2.11% | +0.81% |
| Torpor (`ColumnMap`) | +4.32% | +4.84% | +5.30% | +1.09% | +2.58% | +3.24% |
| TorporThroughTracker | +2.52% | +6.35% | +5.17% | +2.56% | +3.96% | +1.60% |
| **TorporMaterialize** | +8.70% | +8.42% | +8.91% | +5.76% | +4.97% | +2.93% |
| Hand-written, sealed | -2.84% | -1.38% | -0.93% | -0.76% | +0.82% | -0.17% |

| Run | `main` JIT | branch JIT | `main` Native AOT | branch Native AOT |
|---|---|---|---|---|
| 1 | `torpor-bench-20261206-154352-28604-16879` | `torpor-bench-20261206-154352-28606-17788` | `torpor-bench-20261206-154352-28608-18696` | `torpor-bench-20261206-154352-28609-2767` |
| 2 | `torpor-bench-20261206-155906-52226-5782` | `torpor-bench-20261206-155906-52228-6690` | `torpor-bench-20261206-155906-52230-7599` | `torpor-bench-20261206-155906-52231-24437` |
| 3 | `torpor-bench-20261206-161333-73935-22656` | `torpor-bench-20261206-161333-73938-7635` | `torpor-bench-20261206-161333-73941-25382` | `torpor-bench-20261206-161333-73942-9452` |


### Reading

- **The noise floor.** Identical code moves between sandboxes by about 3 points under Native AOT:
  Torpor (`OrderedColumns`) is +1.29 to +3.91% on `main` and +0.68 to +2.11% on the branch, the
  same code. `main`'s Native AOT run 3 has one outlier launch in the hand-written `DbDataReader`
  row (spread 91.6 ns); its P50 is 484.3 ns.
- **`TorporMaterialize` fails the gate in every run on both sides.** Branch: JIT +8.75, +6.57 and
  +5.91%; Native AOT +5.76, +4.97 and +2.93%. `main`: JIT +11.23, +6.54 and +5.55%; Native AOT
  +8.70, +8.42 and +8.91%. It sits 5 to 35 ns above `TorporThroughTracker` by P50 in every run.
- **The other rows move with the noise floor.** Under JIT they are within 2% except one run each
  (`main`'s Torpor run 1, +2.31%). Under Native AOT the direct `ColumnMap` row and the tracker shape
  exceed 2% in every run on `main` (+4.32 to +5.30% and +2.52 to +6.35%) and in some on the branch
  (+2.58, +3.24; +2.56, +3.96%), although they are the same code on both sides.

### Diagnostic decomposition (one run, branch only, not part of the gate)

From `c075bc1`, an unpublished commit on the branch (`223cda5`) that adds two rows to the same
replica: `TorporMaterializeWithoutProbe` (no `TryFind`) and `TorporMaterializeEmptyMap` (a probe
of an empty identity map). Same command and sandbox shape, one run each.

| Row (P50 ns, gate metric) | JIT x64 | Native AOT x64 |
|---|---:|---:|
| Torpor (`ColumnMap`) | 334.9 (+2.44%) | 506.9 (+0.91%) |
| TorporThroughTracker | 333.1 (+1.88%) | 502.8 (+0.09%) |
| TorporMaterializeWithoutProbe | 320.5 (−1.97%) | 499.1 (−0.65%) |
| TorporMaterializeEmptyMap | 334.7 (+2.38%) | 517.4 (+3.00%) |
| TorporMaterialize (16 tracked orders) | 341.0 (+4.30%) | 531.0 (+5.70%) |
| Hand-written, `DbDataReader` | 327.0 | 502.3 |

Sandboxes: `torpor-bench-20261206-162800-95571-5912` (JIT), `torpor-bench-20261206-162800-95572-22750`
(Native AOT).

- The shared path over a `ColumnMap` without the probe is within the gate under both compilers.
  So the per-row cost named in the first part does not decide the gate; the identity-map probe
  does.
- One run only, so the decomposition is a direction, not a gate result.

### Unexplained

- On the in-memory reader (local, Apple M1 Pro), a miss of `EntityEntryTable.TryFind` over 16
  orders costs 6.5 ns (Native AOT) and 3.1 ns (JIT), and the `Materialize` replica sits 7.0 and
  3.0 ns above the `Load` replica. On the real reader the probe costs 20 to 32 ns, and even an
  empty map's probe (which returns before hashing) 14 to 18 ns. Not isolated: no hardware counters
  were read, and the in-memory and cloud numbers come from different machines.

## Phase 3's exception

**Still accepted, with the cause named.** The tracker's shape costs 0.4 to 0.8% of an Npgsql row
under Native AOT because of shared canonical code over `TEntity`, on `main` and before Phase 3
alike, with no fix inside the current contract; the contract option is worth at most about 2 ns
per row. The query path's residual against `HandWrittenTracked` is a separate, accepted exception
(Native AOT +2.59 and +2.66%; JIT passes): most of it sits in Torpor's probe path, not isolated
further; exit condition: slice B's `ColumnMap` baseline variant and probe investigation (see the
top of this report).

## The decision test: `HandWrittenTracked`

- **Row.** `NpgsqlRowBenchmarks.HandWrittenTracked`: `HandWrittenHydration.ReadIdProbeAndHydrate`,
  the hand-written `DbDataReader` code with a `TryGetValue` on a `Dictionary<OrderId, Order>` of
  16 other orders (`NewOrders.Create(16)`) between reading the key and hydrating; the row must
  miss. Commit `6c56b6b`.
- **Runs.** Branch only, as decided: two runs, each starting a JIT and a Native AOT sandbox
  together, same command and sandbox shape as above. Run 1 archived `6c56b6b`; run 2 archived
  `6c56b6b` too (the next commit landed after its upload). Every run is reported.

| Row (mean / P50 / launch spread, ns) | JIT 1 | JIT 2 | Native AOT 1 | Native AOT 2 |
|---|---:|---:|---:|---:|
| Torpor (`OrderedColumns`) | 336.9 / 334.4 / 12.8 | 324.5 / 325.2 / 8.7 | 502.8 / 497.4 / 23.0 | 539.4 / 491.3 / 159.7 |
| Torpor (`ColumnMap`) | 336.1 / 335.3 / 6.3 | 332.1 / 331.3 / 14.9 | 498.0 / 498.1 / 12.2 | 521.4 / 484.7 / 107.3 |
| TorporThroughTracker | 331.5 / 329.7 / 11.7 | 338.5 / 335.0 / 28.6 | 498.5 / 495.3 / 14.3 | 499.4 / 499.4 / 9.1 |
| **TorporMaterialize** | 353.9 / 352.3 / 15.2 | 353.5 / 348.8 / 40.7 | 527.8 / 523.8 / 20.9 | 514.1 / 513.8 / 8.2 |
| Hand-written, sealed | 325.5 / 325.0 / 5.6 | 317.1 / 318.5 / 15.7 | 501.5 / 504.4 / 30.9 | 476.1 / 474.9 / 30.2 |
| Hand-written, `DbDataReader` | 335.3 / 332.8 / 22.5 | 323.6 / 322.9 / 17.8 | 499.0 / 499.0 / 12.5 | 485.4 / 489.1 / 20.9 |
| **Hand-written, tracked** | 354.0 / 348.0 / 24.7 | 350.2 / 348.5 / 19.8 | 515.5 / 511.2 / 21.8 | 501.6 / 501.1 / 2.4 |

| P50 against `HandWrittenTracked` (the gate) | JIT 1 | JIT 2 | Native AOT 1 | Native AOT 2 |
|---|---:|---:|---:|---:|
| **TorporMaterialize** | +1.24% | +0.09% | +2.46% | +2.53% |

Sandboxes: JIT `torpor-bench-20261206-170006-45161-32187` and
`torpor-bench-20261206-171511-68344-31006`; Native AOT `torpor-bench-20261206-170006-45162-16257`
and `torpor-bench-20261206-171511-68345-15076`. Native AOT run 2 has outlier launches in the two
direct Torpor rows (spreads 159.7 and 107.3 ns); the gate rows' spreads are 8.2 and 2.4 ns.

- **The hand-written probe** costs 15.2 and 25.6 ns (JIT) and 12.2 and 12.0 ns (Native AOT) over
  the hand-written row.
- **No regression against `main`:** these runs are branch only, by decision. The three earlier
  runs established that every row, `TorporMaterialize` included, is the same code on `main` and
  the branch and within the noise of identical code.
- **Before the probe fix.** Native AOT missed by about half a point in both runs, JIT passed. The
  two maps held different random orders (`NewOrders.Create` twice), and Torpor's probe called the
  canonical `TryFind`.

### After the probe fix (`a98d91b`)

- **Changes.** `Materialize` and the replica probe with `TryFindIndex` (inlined), and both maps
  were built from one static array of 16 orders (but see "Read with care"). Branch only, two runs, each a JIT and a Native AOT sandbox started
  together; both runs archived `a98d91b`.

| Row (mean / P50 / launch spread, ns) | JIT 1 | JIT 2 | Native AOT 1 | Native AOT 2 |
|---|---:|---:|---:|---:|
| Torpor (`OrderedColumns`) | 340.4 / 339.1 / 15.5 | 336.5 / 333.5 / 13.9 | 474.8 / 473.3 / 6.5 | 480.8 / 477.7 / 21.4 |
| Torpor (`ColumnMap`) | 330.1 / 331.4 / 15.2 | 333.3 / 333.8 / 16.4 | 485.0 / 486.4 / 11.5 | 491.8 / 481.0 / 45.4 |
| TorporThroughTracker | 332.6 / 334.3 / 18.6 | 328.3 / 324.6 / 17.3 | 479.4 / 478.5 / 6.6 | 484.3 / 478.7 / 23.0 |
| **TorporMaterialize** | 353.6 / 353.5 / 6.5 | 360.9 / 365.4 / 22.9 | 510.2 / 511.4 / 22.2 | 500.9 / 501.0 / 13.4 |
| Hand-written, sealed | 321.7 / 318.9 / 18.3 | 327.3 / 327.6 / 3.7 | 461.7 / 460.9 / 7.4 | 462.2 / 460.9 / 7.3 |
| Hand-written, `DbDataReader` | 325.6 / 325.0 / 7.0 | 335.4 / 336.6 / 8.7 | 475.3 / 472.8 / 16.4 | 469.7 / 469.7 / 3.2 |
| **Hand-written, tracked** | 350.7 / 348.9 / 7.5 | 350.8 / 349.7 / 10.7 | 495.0 / 495.3 / 5.8 | 496.5 / 495.4 / 6.7 |

| P50 | JIT 1 | JIT 2 | Native AOT 1 | Native AOT 2 |
|---|---:|---:|---:|---:|
| **TorporMaterialize against `HandWrittenTracked` (the gate)** | +1.32% | +4.49% | +3.25% | +1.13% |
| Torpor's probe (`TorporMaterialize` minus `ColumnMap` row) | 22.1 ns | 31.6 ns | 25.0 ns | 20.0 ns |
| Hand-written probe (tracked minus `DbDataReader` row) | 23.9 ns | 13.1 ns | 22.5 ns | 25.7 ns |
| `ColumnMap` row against hand-written `DbDataReader` | +1.97% | −0.83% | +2.88% | +2.40% |

Sandboxes: JIT `torpor-bench-20261206-174933-21922-30296` and
`torpor-bench-20261206-180506-44906-581`; Native AOT `torpor-bench-20261206-174933-21923-14367`
and `torpor-bench-20261206-180506-44907-17420`.

- **Read with care.** Each BenchmarkDotNet process built its own random keys here, so
  `TorporMaterialize` and `HandWrittenTracked` probed different maps (the claim that both held the
  same 16 orders was wrong). Native AOT +3.25 and +1.13%, JIT +1.32 and +4.49%; superseded by the
  deterministic runs below.

### Deterministic maps and `out bool added` (`6db724f`)

- **Changes.** Both identity maps hold seeded orders 2 to 17 (`SeedOrders.IdAt`) in every process;
  `Materialize` and its replica return `added`. Branch only, two runs, each a JIT and a Native AOT
  sandbox started together; both runs archived `6db724f`.

| Row (mean / P50 / launch spread, ns) | JIT 1 | JIT 2 | Native AOT 1 | Native AOT 2 |
|---|---:|---:|---:|---:|
| Torpor (`OrderedColumns`) | 333.4 / 333.6 / 16.2 | 342.4 / 341.7 / 7.2 | 480.2 / 479.3 / 4.8 | 517.5 / 482.4 / 109.5 |
| Torpor (`ColumnMap`) | 360.3 / 366.1 / 59.1 | 328.3 / 328.5 / 13.5 | 483.8 / 483.3 / 6.5 | 479.5 / 479.7 / 4.8 |
| TorporThroughTracker | 325.5 / 328.7 / 20.1 | 333.5 / 330.7 / 20.7 | 491.1 / 491.0 / 3.7 | 490.7 / 488.4 / 11.7 |
| **TorporMaterialize** | 348.0 / 349.5 / 9.2 | 357.4 / 356.4 / 9.2 | 514.8 / 514.4 / 11.1 | 509.8 / 509.1 / 2.9 |
| Hand-written, sealed | 324.1 / 324.3 / 7.0 | 334.7 / 329.5 / 40.3 | 461.3 / 460.3 / 5.6 | 464.5 / 463.2 / 4.0 |
| Hand-written, `DbDataReader` | 326.9 / 325.7 / 6.3 | 356.3 / 352.9 / 18.7 | 477.6 / 477.2 / 4.4 | 479.3 / 478.7 / 4.4 |
| **Hand-written, tracked** | 346.6 / 345.1 / 11.3 | 363.3 / 362.2 / 11.5 | 501.4 / 501.4 / 4.0 | 496.7 / 495.9 / 4.8 |

| P50 | JIT 1 | JIT 2 | Native AOT 1 | Native AOT 2 |
|---|---:|---:|---:|---:|
| **TorporMaterialize against `HandWrittenTracked` (the gate)** | +1.27% | −1.60% | +2.59% | +2.66% |
| Torpor's probe (`TorporMaterialize` minus `ColumnMap` row) | −16.6 ns | 27.9 ns | 31.1 ns | 29.4 ns |
| Hand-written probe (tracked minus `DbDataReader` row) | 19.4 ns | 9.3 ns | 24.2 ns | 17.2 ns |
| `ColumnMap` row minus hand-written `DbDataReader` row | 40.4 ns | −24.4 ns | 6.1 ns | 1.0 ns |

Sandboxes: JIT `torpor-bench-20261206-184126-1560-9134` and
`torpor-bench-20261206-185547-22694-23746`; Native AOT `torpor-bench-20261206-184126-1561-25972`
and `torpor-bench-20261206-185547-22695-7817`. JIT run 1's `ColumnMap` row has an outlier launch
(spread 59.1 ns), and JIT run 2's hand-written `DbDataReader` row sits 23 ns above its sealed row,
so the JIT differences above are dominated by noise.

- **Verdict: an accepted exception, not a pass.** Native AOT misses in both runs (+2.59 and +2.66%,
  13.0 and 13.2 ns); JIT passes in both.
- **Under Native AOT** Torpor's probe costs 7 to 12 ns more than the hand-written probe, and the
  `ColumnMap` row is 1.0 to 6.1 ns above constant-ordinal code: most of the residual sits in the
  probe path. Why Torpor's probe costs more than a plain `Dictionary` probe is not isolated.
- The clean path did not regress with `added`: `TorporMaterialize`'s Native AOT P50 is 514.4 and
  509.1 ns, against 511.4 and 501.0 ns at `a98d91b` in other sandboxes, within the cross-sandbox
  spread of identical rows (Torpor `OrderedColumns` moved 473.3 to 482.4 ns across the same runs).

### `main` against the branch after `6db724f`

- **Why.** The gate's "no regression against `main`" half had not been rerun after `a98d91b` and
  `6db724f`. One run each, JIT and Native AOT, four sandboxes started together.
- **Harness.** `main` ran from `be83d40`, an unpublished commit on top of `a88a65e` that copies the
  branch's `benchmarks/Torpor.Benchmarks/Hydration` at `3c74ad1` unchanged. The branch ran from
  `3c74ad1`. Every measured row is the same code on both sides: the rows reach only the generated
  persistence, the replicas in the harness and `EntityEntryTable.TryFindIndex`, none of which the
  branch changed (its changes are in the real `Materialize`, the resolver, the cache, the
  `EntityShape` check and the generator).

| P50 (ns) | `main` JIT | branch JIT | `main` Native AOT | branch Native AOT |
|---|---:|---:|---:|---:|
| Torpor (`OrderedColumns`) | 337.6 | 331.4 | 501.3 | 477.0 |
| Torpor (`ColumnMap`) | 328.8 | 332.7 | 497.1 | 485.8 |
| TorporThroughTracker | 324.5 | 340.2 | 509.4 | 485.2 |
| **TorporMaterialize** | 345.0 | 363.8 | 525.0 | 508.7 |
| Hand-written, sealed | 315.5 | 319.9 | 482.9 | 470.0 |
| Hand-written, `DbDataReader` | 323.7 | 325.5 | 497.4 | 476.0 |
| **Hand-written, tracked** | 349.5 | 351.8 | 519.9 | 493.7 (spread 135.5) |
| **TorporMaterialize against tracked** | −1.29% | +3.41% | +0.98% | +3.04% |

Sandboxes: `main` JIT `torpor-bench-20261206-191655-54963-6314`, branch JIT
`torpor-bench-20261206-191654-54966-7223`, `main` Native AOT
`torpor-bench-20261206-191655-54965-7223`, branch Native AOT
`torpor-bench-20261206-191654-54968-8132`. Every row allocates 272 B on both sides.

- **No regression against `main` is established.** Branch minus `main` for `TorporMaterialize` is
  +18.8 ns (JIT) and −16.3 ns (Native AOT), while rows of identical code move by as much between
  the two sandboxes: Torpor (`OrderedColumns`) −6.2 and −24.3 ns, `TorporThroughTracker` +15.7 and
  −24.2 ns.
- **The same code passes the gate on `main`'s sandboxes** (−1.29% JIT, +0.98% Native AOT) and
  misses it on the branch's (+3.41%, +3.04%; the branch's tracked row has an outlier launch,
  spread 135.5 ns). So the gate ratio itself moves by 2 to 5 points between sandboxes here, which
  bounds how much the accepted exception above can be read as a measured cost.

## Local JIT gate: get by id must not regress

- Run on 2026-12-06 on the owner's Apple M1 Pro: `scripts/run-benchmarks.sh --filter
  '*GetByIdBenchmarks.Torpor' '*IdentityMapHit*Torpor*'`, `main` from `2bb420f` (`a88a65e` plus
  the benchmark harness, which no row here uses) against the branch at `c27277a`, each from its own
  worktree, in four interleaved rounds (odd rounds `main` first, even rounds the branch first).
- Before each run the script waited for no other benchmark process, no `run-benchmarks-cloud.sh`
  alive and a 1-minute load below 4. Every run started below 4 (1.78 to 3.59), and no cloud run
  was alive at any start or end. No round was discarded or redone.
- Rule (plan, Phase 3 Verification Plan, amended 2026-12-05): the branch's median of rounds not
  above `main`'s, for time; allocations within `main`'s range.

| Round | Start load (`main`, branch) | `main` get by id | branch get by id | `main` hit, sync / async | branch hit, sync / async |
|---|---|---:|---:|---:|---:|
| 1 | 1.78, 2.55 | 328.4 µs | 330.5 µs | 10.65 / 11.58 ns | 10.57 / 11.76 ns |
| 2 | 3.59, 2.31 | 331.9 µs | 337.1 µs | 10.57 / 11.64 ns | 10.75 / 11.68 ns |
| 3 | 2.87, 2.87 | 333.7 µs | 330.8 µs | 10.61 / 12.55 ns | 10.50 / 11.65 ns |
| 4 | 2.77, 2.97 | 330.1 µs | 328.7 µs | 10.60 / 12.51 ns | 10.79 / 11.74 ns |

(Means. Get by id allocates 4.05 KB and the hits 0 B in every round on both sides.)

- **Get by id passes:** median 330.7 µs on the branch against 331.0 µs on `main`; allocations equal.
- **Identity-map hit, async, passes:** 11.71 against 12.08 ns.
- **Identity-map hit, sync: a formal miss of the local rule, by 0.05 ns.** Accepted by the
  supervisor under the owner's delegation (2026-12-06) as noise on a path this slice does not
  touch; it is not a pass.
  Measured: 10.66 against 10.61 ns (+0.5%). The
  branch's four rounds (10.50 to 10.79 ns) overlap `main`'s (10.57 to 10.65 ns). The path is
  unchanged: `Session.Get` reaches `TryFind` through a virtual slot, and the measured branch only
  added `Materialize`, which no hit calls, after `Load` in the abstract tracker. Reported, not
  rerun.
- **After `a98d91b`,** which moved `Materialize` to `EntityTracker<TEntity>` and so shifted the
  slots of `EntityTracker<TEntity, TId>`'s members by one, a short guarded check of the hits
  alone (`--filter '*IdentityMapHit*Torpor*'`, `main` at `a88a65e` against the branch at
  `a98d91b` plus uncommitted documentation, two interleaved rounds, start loads 2.12 to 2.88, no
  cloud run alive): sync 10.92 and 10.34 ns on the branch against 10.62 and 10.60 ns on `main`
  (medians 10.63 against 10.61 ns); async 11.54 and 11.54 against 12.53 and 11.66 ns; 0 B on both
  sides. The slot shift changes nothing measurable.

## Phase 5, slice B: the probe on x64 and the staged path

### Torpor's probe on x64 (disassembly and in-memory timing)

- **Method.** A throwaway Native AOT probe at `f9dd6b1`, as in "The inspection" above, published
  and disassembled (GNU `objdump -M intel`) on one cloud sandbox,
  `torpor-ilc-probe-x64-20261206-194635` (medium, AMD EPYC, 4 vCPU, TTL 1 h, removed afterwards).
  Timings: `Stopwatch` loops of 5,000,000 calls, 11 interleaved rounds, median, two launches; an
  in-memory reader, with a second `DbDataReader` type loaded so reader calls stay virtual.
- **`TryFindIndex` is inlined on x64.** The real `Materialize` and its replica both load
  `_entries`, then `_identityMap`, null-check it and call
  `Dictionary<OrderId, int>.TryGetValue` directly: no dictionary slot, no helper. The hand-written
  row calls `Dictionary<OrderId, __Canon>.TryGetValue` the same way, minus the `_entries` load (it
  receives the map as a parameter).
- **The two `FindValue` bodies are the same code** apart from entry size and field offsets:
  `EqualityComparer<OrderId>.Default` is devirtualized, `OrderId.Equals` (a `record struct`) is
  inlined as an SSE compare, and `OrderId.GetHashCode` reaches `Guid.GetHashCode`, a small call
  in both.
- **Timed in place, the probes cost the same.** Probe alone: 17.8 to 18.4 ns in every form (exact
  or shared, `int` or reference value). Inside the same shape: Torpor's probe 17.1 and 12.8 ns
  against the hand-written 16.8 and 16.4 ns. The same binary moved the replica by 6.3 ns between
  two launches while the hand-written row moved 0.6 ns.
- **What this supports.** On x64, `TryFindIndex` inlines to the same `TryGetValue` as the plain
  probe, and on an in-memory reader the two cost the same in isolation and in place. It does not
  explain the Npgsql path: in the diagnostic run of `c075bc1` (above), `TorporMaterialize` minus
  `TorporMaterializeWithoutProbe`, both with the virtual call and the shared code, was 31.9 ns,
  and an empty map's probe 18.3 ns, against 1.7 to 3.1 ns of virtual call plus shared code on the
  in-memory reader. Why adding the probe costs 18 to 32 ns next to Npgsql's calls (spilling,
  layout, something else) is not ruled out and not yet re-measured; the cloud gate below is where
  `TorporMaterializeWithoutProbe` measures it like for like.
- **No code change.** Tried on the in-memory probe and rejected: a `TEntity` value, the
  dictionary held as a direct field (no change); moving `Materialize`'s miss path out of line
  (the hit path got slower); a custom comparer (it would bring back interface calls).
- Outside the probe, the real `Materialize` zeroes a 192-byte frame per call (the `OrderSnapshot`
  temporaries) and copies the snapshot on a miss; that is the snapshot's size, not the probe.

### Harness changes (`8cc033c`)

- `HandWrittenTrackedColumnMap`: the hand-written tracked row reading every ordinal through the
  same `ColumnMap` as Torpor's query path. It is the gate's baseline from this slice on.
- `TorporMaterializeWithoutProbe`: the replica's `Materialize` without the probe.
- `TorporMaterializeStaged`: the real tracker (`EntityTracker<Order>`, 16 other orders added), per
  call: open the staging set, `Materialize` (probe the map, probe the set, hydrate, probe the map
  again, capture, stage), drop the set. A real call opens and drops or publishes once per call,
  not per row, so this row overstates the per-row cost by one open and one drop. Its allocation is
  not measured yet; note that `[GlobalSetup]` calls it once to verify the hydration, which creates
  the staging set before BenchmarkDotNet measures, so the row cannot show a first call's
  allocations.

### Local JIT gate (slice B): get by id must not regress

- Run on 2026-12-06 on the owner's Apple M1 Pro: `scripts/run-benchmarks.sh --filter
  '*GetByIdBenchmarks.Torpor' '*IdentityMapHit*Torpor*'`, `main` at `f9dd6b1` (its own worktree)
  against the branch at `3338229`, four interleaved rounds (odd rounds `main` first).
- Before each run the script waited for a 1-minute load below 4, no `run-benchmarks-cloud.sh`, no
  Torpor sandbox in `sbx --cloud ls` and no other benchmark process. Start loads 2.43 to 3.57; no
  cloud run at any start or end. Round 4's `main` run ended at load 7.74 (its start was 2.43). No
  round was discarded or redone.
- The later review refactor (`f2b59f5`) does not touch `Get`, `Load` or the hit path.

| Round | `main` get by id | branch get by id | `main` hit, sync / async | branch hit, sync / async |
|---|---:|---:|---:|---:|
| 1 | 329.2 µs | 332.1 µs | 10.44 / 11.71 ns | 10.66 / 11.58 ns |
| 2 | 330.2 µs | 329.0 µs | 10.49 / 11.71 ns | 10.43 / 11.59 ns |
| 3 | 330.0 µs | 330.2 µs | 10.51 / 11.69 ns | 10.52 / 11.77 ns |
| 4 | 330.5 µs | 328.8 µs | 10.81 / 11.77 ns | 10.48 / 11.59 ns |

(Means. Get by id allocates 4.05 KB and the hits 0 B in every round on both sides.)

- **Passes on the median of rounds:** get by id 329.6 against 330.1 µs; sync hit 10.50 against
  10.50 ns (equal); async hit 11.59 against 11.71 ns. Allocations equal.

### Cloud gate (same-sandbox A/B against `main`)

- **Command.** `scripts/run-benchmarks-cloud.sh --compare main --rounds 3 -- --filter
  '*NpgsqlRowBenchmarks*' --launchCount 3`, then the same with `--runtimes nativeaot10.0`: `main`
  at `24d4fda` (#38) as base, the branch at `eef4d7d` (rebased on it) as head, both in one sandbox,
  rounds alternating which side goes first. Medium sandboxes (4 vCPU / 8 GiB, linux/amd64): JIT
  `torpor-bench-20261206-204425-16938-9480`, Native AOT `torpor-bench-20261206-204430-17172-3371`,
  started together and removed (`sbx --cloud ls` empty afterwards). Decided before the runs: three
  rounds each, judged on the median of rounds; every round reported.
- **Rows on both sides** judge "no regression against `main`"; the rows only the branch has are
  judged within the head side against `HandWrittenTrackedColumnMap`.

| P50 (ns), head side | JIT r1 | JIT r2 | JIT r3 | JIT median | AOT r1 | AOT r2 | AOT r3 | AOT median |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| TorporMaterialize | 360.8 | 353.8 | 356.1 | 356.1 | 500.1 | 491.0 | 502.0 | 500.1 |
| TorporMaterializeWithoutProbe | 335.4 | 333.4 | 334.3 | 334.3 | 479.1 | 477.5 | 476.0 | 477.5 |
| TorporMaterializeStaged | 432.3 | 421.9 | 426.5 | 426.5 | 601.8 | 603.6 | 599.9 | 601.8 |
| HandWrittenDbDataReader | 343.4 | 331.3 | 326.0 | 331.3 | 471.1 | 472.6 | 469.3 | 471.1 |
| HandWrittenTracked | 356.5 | 349.5 | 345.5 | 349.5 | 499.9 | 502.6 | 496.1 | 499.9 |
| **HandWrittenTrackedColumnMap** | 371.0 | 350.6 | 358.1 | 358.1 | 497.4 | 495.7 | 490.9 | 495.7 |

| Against `HandWrittenTrackedColumnMap` (same round) | r1 | r2 | r3 | median of the rounds' ratios | ratio of the medians |
|---|---:|---:|---:|---:|---:|
| **TorporMaterialize, JIT (gate)** | −2.75% | +0.91% | −0.56% | **−0.56%** | −0.56% |
| **TorporMaterialize, Native AOT (gate)** | +0.54% | −0.95% | +2.26% | **+0.54%** | +0.89% |
| TorporMaterialize against `HandWrittenTracked`, JIT | +1.21% | +1.23% | +3.07% | +1.23% | +1.89% |
| TorporMaterialize against `HandWrittenTracked`, Native AOT | +0.04% | −2.31% | +1.19% | +0.04% | +0.04% |
| *Base side:* TorporMaterialize against `HandWrittenTracked`, Native AOT (same code as head) | +3.02% | +2.85% | +2.47% | +2.85% | +2.47% |
| TorporMaterializeStaged, JIT (reported, not gated) | +16.5% | +20.3% | +19.1% | +19.1% | +19.1% |
| TorporMaterializeStaged, Native AOT (reported, not gated) | +21.0% | +21.8% | +22.2% | +21.8% | +21.4% |

| Median P50 (ns), rows on both sides | JIT base | JIT head | JIT head vs base | AOT base | AOT head | AOT head vs base |
|---|---:|---:|---:|---:|---:|---:|
| Torpor (`OrderedColumns`) | 330.0 | 328.0 | −0.61% | 492.6 | 473.7 | −3.84% |
| Torpor (`ColumnMap`) | 336.0 | 335.0 | −0.29% | 496.4 | 478.4 | −3.62% |
| TorporThroughTracker | 328.2 | 327.2 | −0.29% | 503.5 | 490.1 | −2.65% |
| **TorporMaterialize** | 353.6 | 356.1 | **+0.71%** | 518.7 | 500.1 | **−3.58%** |
| HandWrittenDbDataReader | 325.0 | 331.3 | +1.94% | 486.8 | 471.1 | −3.22% |
| HandWrittenTracked | 358.5 | 349.5 | −2.50% | 506.2 | 499.9 | −1.25% |

Every Torpor and hand-written row allocates 272 B on both sides, the staged row included (in the
steady state: `[GlobalSetup]` already created the staging set, see above).

- **Gate: passes on the median of rounds,** JIT −0.56% and Native AOT +0.54% (+0.89% as the ratio
  of the medians) against `HandWrittenTrackedColumnMap`. One Native AOT round (r3) is above 2% (+2.26%).
- **No regression against `main`.** `TorporMaterialize` moves +0.71% (JIT) and −3.58% (Native AOT);
  the rows whose code is the same on both sides move −2.50 to +1.94% (JIT) and −3.84 to −1.25%
  (Native AOT) in the table above.
- **But the builds shift identical code unevenly.** Under Native AOT, `TorporMaterialize` and
  `HandWrittenTracked` are unchanged between base and head, yet their ratio is +2.47% on base and
  +0.04% on head (ratio of the medians): a non-uniform build offset of about 2.3 points, larger than
  the gate's margin. Under JIT the same ratio is −1.37% on base and +1.89% on head.
- **Torpor's probe on the Npgsql path, like for like** (`TorporMaterialize` minus
  `TorporMaterializeWithoutProbe`, against `HandWrittenTracked` minus `HandWrittenDbDataReader`):
  JIT 21.8 against 18.2 ns, Native AOT 22.6 against 28.8 ns, on the head side. Slice A's diagnostic
  run measured 31.9 ns for the same subtraction; why it moved is not isolated.
- **The staged path costs 70 (JIT) to 100 ns (Native AOT) more per row than the replica's miss.**
  The row includes, per call, what a query pays once (open and drop of the set) and what the
  replica leaves out (`Capture`, adding the entity), plus the second and third probes and the copy
  into the set. Not decomposed further; reported, not gated, as decided for this slice. A real
  call pays the open and drop once, not per row.

### The slice A exception

**Inconclusive.** On the head side the query path shows no regression against `main` and is within
2% of both baselines on the median of rounds (one Native AOT round at +2.26% against
`HandWrittenTrackedColumnMap`). But the same, unchanged code is +2.47% against `HandWrittenTracked`
on the base side of the same Native AOT sandbox, so the difference to slice A's miss is within the
same-sandbox build noise, and the exception's status stays open. The canonical-code overhead of
Phase 3 (0.4 to 0.8% of a row, contract change open to the owner) is unchanged.

### Local JIT gate after the guard (`eef4d7d`)

The guard added an enter/exit around every statement, the get-by-id path included, so the local
gate was rerun after the cloud runs ended: `main` `24d4fda` against the branch `eef4d7d`, four
interleaved rounds, same guards (load below 4 at every start, no cloud run). Round 1's `main` run
ended at load 5.35; round 2's `main` sync hit is an outlier (18.16 ns).

| Round | Start load (`main`, branch) | `main` get by id | branch get by id | `main` hit, sync / async | branch hit, sync / async |
|---|---|---:|---:|---:|---:|
| 1 | 2.59, 3.07 | 330.2 µs | 326.7 µs | 10.46 / 11.68 ns | 10.42 / 11.65 ns |
| 2 | 2.35, 2.65 | 327.3 µs | 326.9 µs | 18.16 / 11.67 ns | 10.43 / 11.66 ns |
| 3 | 2.87, 2.27 | 329.8 µs | 328.5 µs | 10.49 / 11.63 ns | 10.53 / 11.75 ns |
| 4 | 3.19, 2.58 | 327.6 µs | 338.1 µs | 10.61 / 11.75 ns | 10.55 / 11.59 ns |

(Means. Get by id allocates 4.05 KB and the hits 0 B in every round on both sides.)

- Medians: get by id 327.7 µs (branch) against 328.7 µs (`main`); sync hit 10.48 against
  10.55 ns; async hit 11.66 against 11.68 ns. **Passes,** with a caveat: `main`'s round 2 sync hit
  (18.16 ns) is an outlier that raises `main`'s sync median; without it `main`'s three rounds are
  10.46 to 10.61 ns, against the branch's 10.42 to 10.55 ns, so the sync hit is level, not faster.
- These numbers were taken at `eef4d7d`. The later fix round guards the flush writes and checks the
  guard once more on a `Get` miss; the get-by-id gate was not rerun after it (no new benchmark runs
  were allowed in that round).
