# Benchmark 0023: table-per-hierarchy against flat entities (#93)

[ADR-0034](../adr/0034-table-per-hierarchy-inheritance.md) maps a class hierarchy to one table. This
note compares it with a flat entity over a table of the same shape and with the same rows.

Written on 2026-12-23. **Development notes, not a public claim.**

**Read this first.** The figures are from one run on a 4 vCPU cloud VM. A time difference is
called "no difference seen" when the two confidence intervals BenchmarkDotNet reports (99.9%) overlap.
An interval covers the samples of one run, so a difference of a few percent may not repeat.

- **A stateless `UpdateMultiple` of cards and wires took 1.22× as long as the flat rows** (P50
  1.334 ms against 1.089 ms) and allocated 14.76 KB against 11.97 KB. It sends one `UPDATE` per
  concrete type, two here, where the flat call sends one.
- **A clean flush of 100 entities took longer:** 1.08× with cards only and 1.11× with cards and
  wires, about 0.1 μs per flush, 0 B on both sides.
- **A stateless `Get` by the subtype took 1.03× as long.**
- **Card-only writes took less:** inserts 0.96× (`Add` and flush) and 0.94× (`InsertMultiple`), a
  stateless update 0.92×. A subtype writes two columns fewer than the flat class.
- **In every other pair no difference in time was seen.**
- **The hierarchy allocated less** for inserts (0.82×–0.84×), queries (0.91×–0.94×) and a stateless
  update of cards only (0.91×). The flat class is a wider object than a subtype, and its writes bind
  the columns of both subtypes.

This run does not compare flat entities before and after table-per-hierarchy was added. A later,
separate comparison does: [Flat tables before and after the hierarchy work](#flat-tables-before-and-after-the-hierarchy-work).

## Machine and method

| Item | Value |
|---|---|
| Machine | Cloud VM, 4 vCPU (Arm Neoverse-V2), 8 GB, Debian GNU/Linux 13 (trixie) in the Docker Hardened Images build, Docker 29.10.2 |
| PostgreSQL | `postgres:17-alpine` (17.12), Docker limits 2 CPUs / 2 GiB, on the same machine as the benchmark |
| .NET | SDK 11.0.100, runtime 10.0.16 (Arm64 RyuJIT, JIT only); BenchmarkDotNet 0.15.8 `MemoryDiagnoser`, 3 launches |
| Commit | `2416c13` (`bench/93-tph-benchmarks`) |
| Dataset | Two tables of the same shape, each with 100 card rows and 100 wire rows inserted alternately, autovacuum off |

Command:

```bash
scripts/run-benchmarks.sh --filter '*Hierarchy*' --launchCount 3
```

It was run once: 34 benchmarks. The measured commit is older than the `main` this note was merged
with, which has later changes to the library; they were not measured. The setups of the `Get`,
`Query`, insert, dirty flush and update benchmarks gained checks after the run, which execute the
measured operations before measuring starts; nothing was measured again with them.

The benchmark assembly registers all its mappings in one `TorporMappings.AddTo`, so the four new
ones add 32 B to each per-session array with a slot per entity type in the other benchmarks that
call it: 32 B for a session, 64 B for a stateless session that reads. The code is in `benchmarks/Torpor.Benchmarks/Hierarchy/`.
BenchmarkDotNet warned that insert and stateless update iterations are shorter than the 100 ms it
recommends. The figures taken from the warning, about 18 ms for the inserts and about 29–38 ms for
the stateless updates, are of the shortest iterations it names, not of typical ones.

`Ratio` and `Alloc ratio` are BenchmarkDotNet's own, against the flat row above. `Ratio` is the mean
of the distribution of the ratios, so it can differ from the quotient of the two means and from that
of the two P50s; `StatelessMixed` of the inserts is the one row where `Ratio` and the P50s point in
opposite directions.

The `Mean ± error` column is the mean and half of its 99.9% confidence interval.

## Clean flush

A session holds 100 loaded, unchanged entities and flushes. `CleanSubtype` tracks cards, next to the
flat card rows; `CleanMixed` tracks 50 cards and 50 wires through the root, next to the same flat
rows.

| Benchmark | Mean ± error | P50 | Allocated | Ratio ± SD | Verdict |
|---|---:|---:|---:|---:|---|
| CleanFlatCards | 1.081 ± 0.011 μs | 1.072 μs | 0 B | 1.00 | baseline |
| CleanSubtype | 1.167 ± 0.003 μs | 1.165 μs | 0 B | 1.08 ± 0.02 | slower |
| CleanFlatMixed | 1.062 ± 0.005 μs | 1.060 μs | 0 B | 1.00 | baseline |
| CleanMixed | 1.180 ± 0.005 μs | 1.175 μs | 0 B | 1.11 ± 0.01 | slower |

The cause of this difference was not investigated.

## Dirty flush

The same sessions, with the amount of every entity changed before each flush.

| Benchmark | Mean ± error | P50 | Allocated | Ratio ± SD | Alloc ratio | Verdict |
|---|---:|---:|---:|---:|---:|---|
| DirtyFlatCards | 3.592 ± 0.031 ms | 3.585 ms | 111.03 KB | 1.00 | 1.00 | baseline |
| DirtySubtype | 3.554 ± 0.030 ms | 3.537 ms | 111.05 KB | 0.99 ± 0.02 | 1.00 | no difference seen |
| DirtyFlatMixed | 4.146 ± 0.060 ms | 4.143 ms | 111.05 KB | 1.00 | 1.00 | baseline |
| DirtyMixed | 4.099 ± 0.061 ms | 4.009 ms | 111.01 KB | 0.99 ± 0.08 | 1.00 | no difference seen |

## Get by identifier

One card row by identifier, a new session each time. The flat entity, the hierarchy read by its
root (`Root`) and by its subtype (`Subtype`).

| Benchmark | Mean ± error | P50 | Allocated | Ratio ± SD | Alloc ratio | Verdict |
|---|---:|---:|---:|---:|---:|---|
| Flat | 181.1 ± 2.0 μs | 181.1 μs | 4.52 KB | 1.00 | 1.00 | baseline |
| Root | 182.0 ± 2.2 μs | 182.4 μs | 4.46 KB | 1.01 ± 0.04 | 0.99 | no difference seen |
| Subtype | 182.1 ± 2.2 μs | 182.1 μs | 4.51 KB | 1.01 ± 0.04 | 1.00 | no difference seen |
| StatelessFlat | 170.9 ± 2.0 μs | 171.5 μs | 3.63 KB | 1.00 | 1.00 | baseline |
| StatelessRoot | 170.6 ± 2.0 μs | 171.1 μs | 3.61 KB | 1.00 ± 0.04 | 1.00 | no difference seen |
| StatelessSubtype | 176.7 ± 2.0 μs | 177.3 μs | 3.66 KB | 1.03 ± 0.04 | 1.01 | slower |

## Query

100 rows from one criteria query. `Root` and `FlatMixed` read without a predicate and get cards and
wires. `Subtype` and `FlatCards` send the same filter on the discriminator column, so their ratio
leaves the cost of the predicate out.

| Benchmark | Mean ± error | P50 | Allocated | Ratio ± SD | Alloc ratio | Verdict |
|---|---:|---:|---:|---:|---:|---|
| FlatMixed | 230.0 ± 2.7 μs | 230.1 μs | 64.79 KB | 1.00 | 1.00 | baseline |
| Root | 231.6 ± 2.1 μs | 230.8 μs | 60.72 KB | 1.01 ± 0.03 | 0.94 | no difference seen |
| FlatCards | 243.5 ± 3.1 μs | 243.6 μs | 61.56 KB | 1.00 | 1.00 | baseline |
| Subtype | 247.7 ± 2.9 μs | 247.4 μs | 57.23 KB | 1.02 ± 0.03 | 0.93 | no difference seen |
| StatelessFlatMixed | 226.4 ± 2.6 μs | 226.4 μs | 33.46 KB | 1.00 | 1.00 | baseline |
| StatelessRoot | 225.1 ± 3.3 μs | 225.7 μs | 31.13 KB | 1.00 ± 0.06 | 0.93 | no difference seen |
| StatelessFlatCards | 255.3 ± 2.7 μs | 255.4 μs | 30.27 KB | 1.00 | 1.00 | baseline |
| StatelessSubtype | 251.2 ± 2.6 μs | 251.3 μs | 27.63 KB | 0.98 ± 0.04 | 0.91 | no difference seen |

## Insert

1,000 new rows: `Add` of each and one flush, or a stateless `InsertMultiple`. The `Cards` pairs
insert cards only and the `Mixed` pairs cards and wires alternately, each next to flat rows with the
same values. The flat entity binds two columns that a subtype leaves out.

| Benchmark | Mean ± error | P50 | Allocated | Ratio ± SD | Alloc ratio | Verdict (time) |
|---|---:|---:|---:|---:|---:|---|
| FlatCards | 19.56 ± 0.23 ms | 19.25 ms | 2.47 MB | 1.00 | 1.00 | baseline |
| Subtype | 18.83 ± 0.32 ms | 18.25 ms | 2.08 MB | 0.96 ± 0.08 | 0.84 | faster |
| FlatMixed | 19.77 ± 0.29 ms | 19.34 ms | 2.47 MB | 1.00 | 1.00 | baseline |
| Mixed | 19.40 ± 0.50 ms | 18.34 ms | 2.08 MB | 0.98 ± 0.13 | 0.84 | no difference seen |
| StatelessFlatCards | 19.36 ± 0.30 ms | 18.89 ms | 2.14 MB | 1.00 | 1.00 | baseline |
| StatelessSubtype | 18.14 ± 0.20 ms | 17.91 ms | 1.75 MB | 0.94 ± 0.07 | 0.82 | faster |
| StatelessFlatMixed | 19.11 ± 0.11 ms | 19.04 ms | 2.13 MB | 1.00 | 1.00 | baseline |
| StatelessMixed | 19.59 ± 0.73 ms | 18.15 ms | 1.75 MB | 1.03 ± 0.13 | 0.82 | no difference seen |

The first of the three launches of the stateless `StatelessMixed` insert was slow: its median was
24.48 ms, against 18.34 ms and 18.01 ms in the other two. That is why its mean is above the flat one
while its P50 is below.

The stateful `Mixed` insert had a lower median than `FlatMixed` in all three launches (about 5%),
while the intervals of their means overlap, so no difference is claimed.

## Stateless update

A stateless `UpdateMultiple` of 100 detached rows with a new amount. `StatelessSubtype` writes cards
only and `StatelessMixed` 50 cards and 50 wires, each next to the flat rows of the same kinds. The
flat entity updates every column of its table but the key, and a subtype only its own and the root's.

| Benchmark | Mean ± error | P50 | Allocated | Ratio ± SD | Alloc ratio | Verdict |
|---|---:|---:|---:|---:|---:|---|
| StatelessFlatCards | 1.131 ± 0.013 ms | 1.119 ms | 12.03 KB | 1.00 | 1.00 | baseline |
| StatelessSubtype | 1.039 ± 0.015 ms | 1.017 ms | 10.92 KB | 0.92 ± 0.08 | 0.91 | faster |
| StatelessFlatMixed | 1.110 ± 0.014 ms | 1.089 ms | 11.97 KB | 1.00 | 1.00 | baseline |
| StatelessMixed | 1.350 ± 0.016 ms | 1.334 ms | 14.76 KB | 1.22 ± 0.10 | 1.23 | slower |

### Why the mixed update costs more

`HierarchyStatelessWrites` groups a call that holds several concrete types by type, and
`TypeBucketedUpdateExecution` executes one column-array `UPDATE` for each group, all inside one
transaction. The statements differ: each sets the root's columns and those of one subtype.

The statements were counted in the PostgreSQL log (`log_statement=all`, a `--job Dry` run of the two
mixed benchmarks at `f7f7eb0`), over 66 operations of each:

| Benchmark | Sent per operation |
|---|---|
| StatelessFlatMixed | `BEGIN`, one `UPDATE` of 100 rows, `COMMIT` |
| StatelessMixed | `BEGIN`, one `UPDATE` of the cards, one `UPDATE` of the wires, `COMMIT` |

The second `UPDATE` is executed and its result read after the first, so it is one more round trip,
with its own command, parameters and reader. The run does not separate how much of the 0.245 ms and
the 2.79 KB each of these accounts for.

[ADR-0034](../adr/0034-table-per-hierarchy-inheritance.md) expects this: §3.4 runs one column-array
`UPDATE` per type that has two or more rows, inside one transaction (open question 5).

## Flat tables before and after the hierarchy work

A separate comparison, on flat entities only. The base is `e783039d`, the last commit before the
first code of [ADR-0034](../adr/0034-table-per-hierarchy-inheritance.md), and the head is
`dfb27dc9`. Everything merged between the two is in the comparison, not only that ADR.

The comparison was run on two identical 4 vCPU Arm cloud VMs, in two halves of the Torpor methods,
each with the default launch count:

```bash
scripts/run-benchmarks.sh --filter '*.GetByIdBenchmarks.Torpor' '*.LoadManyByIdBenchmarks.Torpor' '*.ChildrenOfOneBenchmarks.Torpor*' '*.StatelessListBenchmarks.*' '*.HydrationBenchmarks.Torpor*'
```

```bash
scripts/run-benchmarks.sh --filter '*.CleanFlushBenchmarks.Torpor*' '*.UnchangedFlushBenchmarks.Torpor' '*.LoadModifyFlushBenchmarks.Torpor' '*.InsertManyBenchmarks.Torpor' '*.UpdateManyBenchmarks.Torpor'
```

Each half ran on one VM, with both sides on it, in 4 interleaved rounds: the base first in rounds 1
and 3, the head first in rounds 2 and 4. A figure below is the median of the 4 P50s of a side.

Single rounds can be far from it, and every deviation above 10% is in round 2 of the head: three
`ChildrenOfOne` rows 33% to 39% over the head median, and `LoadModifyFlush` 20% over it. The largest
deviation on the base is 9%.

| Benchmark | Base | Head | Head against base |
|---|---:|---:|---:|
| ChildrenOfOneBenchmarks.Torpor, 10 children | 353.6 μs | 356.4 μs | +0.81% |
| ChildrenOfOneBenchmarks.TorporFetch, 10 children | 359.2 μs | 361.9 μs | +0.74% |
| ChildrenOfOneBenchmarks.Torpor, 100 children | 351.6 μs | 359.1 μs | +2.12% |
| ChildrenOfOneBenchmarks.TorporFetch, 100 children | 351.0 μs | 360.1 μs | +2.59% |
| GetByIdBenchmarks.Torpor | 177.2 μs | 178.7 μs | +0.82% |
| LoadManyByIdBenchmarks.Torpor, 10 | 1.303 ms | 1.323 ms | +1.50% |
| StatelessListBenchmarks.Tracked, 1000 | 2.462 ms | 2.477 ms | +0.63% |
| StatelessListBenchmarks.ReadOnly, 1000 | 2.130 ms | 2.170 ms | +1.90% |
| StatelessListBenchmarks.Stateless, 1000 | 1.965 ms | 1.980 ms | +0.79% |
| StatelessListBenchmarks.Dto, 1000 | 1.347 ms | 1.349 ms | +0.19% |
| HydrationBenchmarks.Torpor | 53.55 ns | 54.53 ns | +1.85% |
| HydrationBenchmarks.TorporThroughTracker | 61.28 ns | 61.75 ns | +0.77% |
| InsertManyBenchmarks.Torpor, 10 | 539.8 μs | 539.6 μs | -0.02% |
| InsertManyBenchmarks.Torpor, 100 | 2.756 ms | 2.761 ms | +0.19% |
| LoadModifyFlushBenchmarks.Torpor | 417.2 μs | 424.9 μs | +1.82% |
| UnchangedFlushBenchmarks.Torpor | 188.2 μs | 188.8 μs | +0.32% |
| UpdateManyBenchmarks.Torpor, 10 | 2.062 ms | 2.071 ms | +0.44% |
| UpdateManyBenchmarks.Torpor, 100 | 16.23 ms | 16.18 ms | -0.28% |
| CleanFlushBenchmarks.TorporFlush | 73.85 ns | 91.87 ns | **+24.39%** |

In the full reports of the first round, what each side allocates is equal within 0.1 KB.

Every row is within 3% but `CleanFlushBenchmarks.TorporFlush`, which went from 73.85 to 91.87 ns
(+24%).

Without that row, 16 of the other 18 are slower on the head, by 0.19% to 2.59%; only `InsertMany` of
10 and `UpdateMany` of 100 are not. Each of these differences is small enough to be noise, but this
measurement cannot tell a general cost of 1% to 2% from noise. A longer comparison of the read half followed the
clean-flush fix, [below](#the-read-half-again-with-a-noise-control).

The clean flush was then run at single commits:

```bash
scripts/run-benchmarks.sh --filter '*.CleanFlushBenchmarks.TorporFlush' --launchCount 2
```

The means were 73.5 ns at `e783039d`, 74.9 ns (± 0.7) at `7cb7f4d7` (#158, the hierarchy mapping
declarations and their reading by the generator) and 91.3 ns at `8ab67de9`, the next commit (#159,
element collections, [ADR-0036](../adr/0036-element-collections.md)). The later commits measured
gave 92 to 94 ns, except `5e71bfd8`, whose run was noisy (104.2 ± 8.2 ns). The step is therefore at
#159 and does not come from the hierarchies. The 1.4 ns between the first two commits is not settled:
their intervals do not overlap, but each is from a single run. The cause inside #159 was found and
fixed afterwards ([#93](https://github.com/danfma/Torpor/issues/93),
[benchmark 0024](0024-clean-flush-write-kinds.md)): types without collections are back to about 1 ns of
before, and a type that owns a collection keeps about 8%.

### The read half again, with a noise control

Base `e783039d`, head `0ed9d8b1`, all on one 4 vCPU Arm cloud VM. The control is a second build of the
base in its own worktree. The head was built with the base's benchmarks (the benchmark files added
since were removed, and `NoLoaderSession` kept the head's signatures), so both sides register the same
mapped types. There were 6 rounds of base and head in ABBA order, with the control in the first 4. No
build or other benchmark was started during a run; idle tool processes stayed on the VM.

A row is called slower or faster when the difference of the median P50s is larger than the control's
and every round has the same sign.

- **`CleanFlushBenchmarks.TorporFlush` is slower: 73.9 ns to 80.5 ns (+8.9%)**, +8.8% and +9.1% per
  round, against +2.0% for the control. It had only 2 rounds, of the 4 planned, for lack of time.
  [Benchmark 0024](0024-clean-flush-write-kinds.md) measured +8% for this flush after its fix, and
  puts it on types that own a collection. This run did not look for a cause. It was run again in 4
  rounds with the [write half](#the-write-half-with-a-noise-control).
- **None of the 12 rows of the read half is distinguishable.** Their differences of medians run from
  -3.99% to +1.08%, and 11 of the 12 are below zero, as is the control in most of them. No row shows
  the 1% to 2% cost of the earlier run. This does not show that the cost is zero: single rounds of
  the control differed from the base by up to 9.6%.
- **Allocations** differ by at most about 0.1 KB per operation. On `TorporFetch` and on
  `StatelessList.Stateless` the head's figures are slightly above both base builds (up to about
  0.1 KB of 727 KB). This was not investigated.
- `InsertMany`, `UpdateMany` and `LoadModifyFlush` were measured later, in
  [the write half](#the-write-half-with-a-noise-control).

Every row, with its per-round figures and the control's, is in
[the rounds of this comparison](0023-flat-long-rounds.md).

### The write half, with a noise control

The same base (`e783039d`), head (`0ed9d8b1`) and control, built the same way, on another 4 vCPU Arm
cloud VM of the same shape. The 16 benchmark files added since the base were removed from the head,
and its `NoLoaderSession` was kept, so that is the only difference under `benchmarks/`. There were 8
rounds, the control in all of them, in the order base, head, control in odd rounds and control,
head, base in even rounds, each with the default launch count. Build servers were off and no build
or other benchmark was started during a run; idle tool processes stayed on the VM.

```bash
scripts/run-benchmarks.sh --filter '*.InsertManyBenchmarks.Torpor' '*.UpdateManyBenchmarks.Torpor' '*.LoadModifyFlushBenchmarks.Torpor'
```

The verdicts follow the rule of the read half.

| Row | Rounds | Base P50 | Head P50 | Difference | Per round | Control (rounds) | Control per round | Allocated base / head / control | Verdict |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| InsertManyBenchmarks.Torpor Count=10 | 8 | 533.6 μs | 533 μs | -0.12% | -15.02% to +24.06% | +5.00% (8) | -18.31% to +36.94% | 33.19 KB to 33.31 KB / 33.15 KB to 33.31 KB / 33.27 KB to 33.30 KB | not distinguishable |
| InsertManyBenchmarks.Torpor Count=100 | 8 | 2.737 ms | 2.729 ms | -0.28% | -8.17% to +10.87% | +1.70% (8) | -10.44% to +16.10% | 293.59 KB to 293.63 KB / 293.59 KB to 293.64 KB / 293.60 KB to 293.66 KB | not distinguishable |
| LoadModifyFlushBenchmarks.Torpor | 8 | 421.5 μs | 425.2 μs | +0.87% | -22.56% to +56.02% | +12.18% (8) | -13.51% to +47.26% | 7.26 KB to 7.29 KB / 7.26 KB to 7.30 KB / 7.26 KB to 7.30 KB | not distinguishable |
| UpdateManyBenchmarks.Torpor Count=10 | 8 | 2.065 ms | 2.083 ms | +0.83% | -27.68% to +20.79% | -3.67% (8) | -29.79% to +35.58% | 38.33 KB to 38.36 KB / 38.34 KB to 38.37 KB / 38.33 KB to 38.35 KB | not distinguishable |
| UpdateManyBenchmarks.Torpor Count=100 | 8 | 16.62 ms | 16.29 ms | -1.98% | -14.62% to +15.82% | -1.84% (8) | -11.39% to +20.54% | 333.15 KB to 333.23 KB / 333.18 KB to 333.25 KB / 333.16 KB to 333.21 KB | not distinguishable |

- **None of the 5 rows of the write half is distinguishable.** Their differences of medians run from
  -1.98% to +0.87%, and each has rounds of both signs. No row is slower, so no commit was searched
  for.
- **This does not show that the cost is zero, or below 3%.** The control, a second build of the base,
  differed from it by +12.18% in `LoadModifyFlush`, +5.00% in `InsertMany` of 10 and -3.67% in
  `UpdateMany` of 10, and by up to 47.26% in a single round.
- **Allocations:** the median per operation differs between base and head by at most 25 bytes.

The clean flush was run again in 4 rounds, with the control in all of them:

| Row | Rounds | Base P50 | Head P50 | Difference | Per round | Control (rounds) | Control per round | Allocated base / head / control | Verdict |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| CleanFlushBenchmarks.TorporFlush | 4 | 74.1 ns | 81.73 ns | +10.29% | +5.02% to +15.90% | +1.39% (4) | -3.29% to +2.05% | 0 B / 0 B / 0 B | slower |

`CleanFlushBenchmarks.TorporFlush` is **slower, by 10.29%** (74.1 ns to 81.73 ns), 0 B on every side.
It is the flush of an order, which owns a collection. This run did not look for a cause;
[benchmark 0024](0024-clean-flush-write-kinds.md) is where the cost of such types is examined.

The rounds of both are in [the rounds of this comparison](0023-flat-long-rounds.md#write-half).
