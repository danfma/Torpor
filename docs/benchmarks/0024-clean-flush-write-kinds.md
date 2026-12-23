# Benchmark 0024: the clean flush after element collections (#93)

[ADR-0036](../adr/0036-element-collections.md) added two write kinds to the flush, for the rows of a
collection table. The clean flush of a session with no element collection became slower. This note
records the cause, the fix and what is left of the cost.

Written on 2026-12-23. **Development notes, not a public claim.**

**Read this first.** The figures come from a 4 vCPU cloud VM. Two builds of the same code can differ
by about 1 ns on a flush of about 74 ns, and the same build measured in two sessions gave 73.1 ns
and 75.3 ns. Compare figures of one table only.

- **The regression:** the clean flush of one unchanged order went from 73.8 ns to 92.6 ns (+25%).
- **With the fix:** 80.0 ns (+8% over the code before element collections). The goal set for this fix
  on #93 was 3%, and it was not met.
- **Types that own no collection are back** to about 1 ns of the earlier figure.
- **A type that owns a collection keeps** about 6–8 ns per flush, in the cascade pass.
- **0 B** on every clean flush, and the write paths allocate what they allocated before.

## Machine and method

| Item | Value |
|---|---|
| Machine | Cloud VM, 4 vCPU (Arm Neoverse-V2), Debian GNU/Linux 13 (trixie) |
| .NET | SDK 11.0.100, runtime 10.0.16 (Arm64 RyuJIT); BenchmarkDotNet 0.15.8, `MemoryDiagnoser`, 2 launches |
| Base | `e783039d`, the commit before element collections (#159) |
| Main | `71e7dbc4` |
| Fix | `39d91820` |

Command, one filter per run:

```bash
scripts/run-benchmarks.sh --filter '*.CleanFlushBenchmarks.TorporFlush' --launchCount 2
```

Rounds were interleaved: every build once per round, in the reverse order every other round.

## The cause

One change was removed at a time from `b09f675c`, and `CleanFlushBenchmarks.TorporFlush` measured
again (two runs, P50).

| Build | P50 | Against main |
|---|---|---|
| Base, `e783039d` | 74.3 ns | |
| Main, `b09f675c` | 92.0 and 92.5 ns | |
| Element kinds not walked | 85.8 and 83.1 ns | −6 to −9 ns |
| No `ResetElementWrites` / `AcceptElementWrites` work per flush | 89.0 and 88.8 ns | −3 ns |
| No `try` around the cascade pass | 90.0 and 89.0 ns | −2 to −3 ns |
| No per-entity read of `ElementWrites` | 92.3 ns | none |
| No new fields in `CollectionCascade` | 92.1 ns | none |
| The two kinds, the per-flush work, the `try` and the fields all removed | 75.1–76.1 ns | −16 to −17 ns |

The largest part is the walk: each flush asked every tracker for two more write kinds, although no
mapping had an element collection.

## The fix

Each tracker declares the write kinds its type can write, and `FlushOrder` walks the kinds of the
trackers it holds. The settlement of element rows visits no tracker unless one of them can write
such rows. See [ADR-0036](../adr/0036-element-collections.md), section 4.

## Clean flush of one order

Four interleaved rounds, P50, 0 B allocated on all three.

| Build | Rounds (ns) | Median | Against base |
|---|---|---|---|
| Base | 74.43, 74.17, 73.22, 73.48 | 73.83 ns | |
| Main | 92.78, 93.16, 91.37, 92.46 | 92.62 ns | +25.5% |
| Fix | 81.05, 79.87, 79.98, 80.07 | 80.02 ns | +8.4% |

## Per flush, per tracked type or per entity

A scratch benchmark, not committed, flushed one unchanged entity of each of one or two types that own
no collection (one run each). Its setup was that of `CleanFlushMatrixBenchmarks`: one session, one
`Get` of the customer numbered 1 (`SeedChildren.CustomerIdAt(1)`), and for two types one more of the
line `SeedChildren.LineIdAt(1, 1)`. The benchmark is `_session.Flush()`.

| Tracked types | Base | Main | Fix |
|---|---|---|---|
| One (`Customer`) | 41.8 ns | 50.5 ns | 42.7 ns |
| Two (`Customer`, `OrderLine`) | 81.3 ns | 104.8 ns | 82.5 ns |

`CleanFlushMatrixBenchmarks`, default session (not read-only), one run each. Base and main (`c862af3d`
here) were run in an earlier session than the fix.

| Type, entities | Base | Main | Fix |
|---|---|---|---|
| `Customer`, 1 | 42.0 ns | 50.6 ns | 42.5 ns |
| `Customer`, 1000 | 3869 ns | 3841 ns | 3879 ns |
| `OrderLine`, 1 | 44.0 ns | 53.2 ns | 45.1 ns |
| `OrderLine`, 1000 | 6224 ns | 6211 ns | 6177 ns |
| `Order` (owns a collection), 1 | 74.1 ns | 93.6 ns | 81.6 ns |
| `Order`, 100 | 1919 ns | 2015 ns | 1915 ns |
| `Order`, 1000 | 22459 ns | 24692 ns | 22118 ns |

- The added cost was **per tracked type**: about 9 ns for the first and more for the second.
- There was none per entity for a type that owns no collection.
- `Order` also paid up to about 2 ns per entity on main at 1000 entities. The fix removes it.

## Other paths

Main against the fix, two interleaved rounds, median of the two P50 values.

| Benchmark | Main | Fix | Difference |
|---|---|---|---|
| `LoadModifyFlush` | 448 μs | 422 μs | −6% |
| `InsertMany`, 10 | 554 μs | 551 μs | 0% |
| `InsertMany`, 100 | 2823 μs | 2839 μs | +1% |
| Element edit and read (8 cases) | | | −14% to +9% |
| Element clean flush, without the collection, 1 owner | 50.4 ns | 43.1 ns | −15% |
| Element clean flush, unread bag, 1 owner | 102.9 ns | 103.6 ns | +1% |
| Element clean flush, read bag, 1 owner | 100.8 ns | 104.2 ns | +3% |
| Element clean flush, document, 1 owner | 800.8 ns | 792.7 ns | −1% |

The database sets the time of the first four rows: their two rounds differ by up to 30% for one
build, so only a large change would show. The read bag of one owner was about 3 ns slower in both
rounds, and was not in an earlier pair of four rounds (100.9 ns against 100.4 ns, on an earlier
build of the fix).

Allocations of the write paths were within a few tens of bytes of main in both directions, the size
of the run-to-run difference.

## What is left

The difference that remains is in the cascade pass, which runs only for a type that owns a
collection: the `try` region that rejects the element rows of a failed flush, the calls that reset
and accept them, and the two fields they added. Each is worth about 1–3 ns. Removing them needs the
pass to learn, while it runs, that an element tracker can appear during it. That means restructuring
the cascade pass, so the rest is left as it is.

Tried and dropped:

| Variant | Why dropped |
|---|---|
| Testing each kind against a set of bits inside the walk | About 3 ns slower than walking an array of the kinds |
| A list of the trackers that write element rows | 16 bytes more per session, about 100 bytes with element collections |
| Moving the failure handling into a method that is not inlined | No reliable difference |

## A check without timing

`FlushOrderWriteKindsTests` records what a clean flush asks each tracker for. A change that makes
every session walk one more kind fails it on any machine.
