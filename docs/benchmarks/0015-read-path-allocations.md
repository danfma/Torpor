# Benchmark 0015: where the bytes of loading children go, and why a fetch weighed more than batched lazy loading

Note 0011 measured two things and explained neither: listing 100 owners and loading their children
with `criteria.Fetch(...)` allocated **more** than the batched lazy path (941 KB against 748 KB with 10
children each, 8,859 KB against 6,322 KB with 100), and both Torpor paths allocated 4 to 6 times what
hand-written `fk = ANY($1)` code does (6,322 KB against 1,449 KB at 100 × 100). This note attributes the
read path's bytes per child and per owner phase by phase without a database (the method of note 0014),
names the rows that made the fetch heavier, removes what was avoidable and cheap, pins the result, and
measures the change against `main` (`4b13012`) with the benchmarks of note 0011.

Written on 2026-12-08. **Development notes, not a public claim.**

**Read this first.**

- **The fetch was heavier for one reason: the staging set.** A fetch must hold every child it read until
  the call succeeds (ADR-0017, Decision 8: all or nothing), and the set that held them was a `List` and
  a `Dictionary`, both growing by doubling. 10,000 children cost about 344 B each there (the doubling
  garbage of a list of 80 B entries and of a 32 B dictionary entry growing to 16,384 slots), against
  about 84 B each for batched lazy loading, which stages four sets of 2,500 and, as `main` always did
  (its list and dictionary were emptied with `Clear`, which keeps their capacity), **reuses the same
  storage** after the first call. Everything else on the two paths is the same code, byte for byte
  (grouping, the copy without deleted children, filling the bags, the owners). That is the 260 B per
  child between 916 and 650 at 100 owners. At 10 owners both paths are one statement and cost the same.
- **The set did not have to double.** It now keeps its rows in chunks that are never copied and finds an
  identifier through a table of entry indexes (a type of its own), and the publication reserves the identity map and the
  entry arrays once (the entry table doubled through every size on the way, about 350 B per child at
  10,000 children, for lazy loading too). Atomicity is untouched: nothing is published before the call
  succeeds, the staging set still holds every child.
- **Result, bytes per child at 100 owners (public seams, scripted driver, exact):** batched lazy 650 → 406,
  fetch 916 → 381, `Get(id, association)` 806 → 411. A fetch now allocates 25 B per child **less** than
  batched lazy loading at 100 owners and the same at 10. In the real benchmarks (PostgreSQL, 4 runs,
  base and head alternating) 100 × 100 allocates 6,323 → 3,986 KB (lazy) and 8,858 → 3,742 KB
  (fetch); 100 × 10, 749 → 560 and 941 → 530 KB. The hand-written `= ANY` form allocates 1,449 KB there:
  Torpor is now 2.6 times that for the fetch (6.1 before) and 2.8 for lazy loading (4.4 before).
- **What remains is mostly the tracked ORM** (the entity, its snapshot, its identity-map entry: 194 B
  of the 381, plus the driver's own 72 B) and the set that makes the fetch atomic (87 B); the avoidable
  remainder that is not small is listed with its bytes at the end.
- Time: the gate measured no gain and none is claimed (see "The gate"); the rows that did not change
  are the controls.

## Machine and method

| Item | Value |
|---|---|
| Machine | Apple M1 Pro, 10 cores, 16 GB, macOS 26 (Darwin 25.6), shared with other work; nothing of mine ran during a measurement; other load was not measured |
| PostgreSQL | `postgres:17-alpine` in Docker Desktop 29.10.1, limited to 2 CPUs and 2 GiB, a fresh container per run (`scripts/run-benchmarks.sh`) |
| .NET | runtime 10.0.15, SDK 11.0.100, Arm64 RyuJIT (JIT only; Native AOT not run); BenchmarkDotNet `MemoryDiagnoser` |
| Job | `--launchCount 1 --warmupCount 5 --iterationCount 12` (note 0011's) |
| Pinning | none: macOS has no `taskset` |

**The probe** (`tests/Torpor.Allocations.Tests`, `Reads/`, no Docker, the same bytes on every run and,
within a few bytes, on both target frameworks) runs the sample's `Order` and `OrderLine` through the
session's public seams over the scripted driver of `Torpor.Tests`, with a new reader (`RowSetReader`)
that returns M owners and M × N lines with realistic columns: every column of the real tables, the
text columns a **new string per read, as Npgsql allocates** (the 24-character description is 72 B), no
boxing. Three loads, after four warm-up runs, as the smallest of three, tiered compilation off:

- **L**: `Query<Order>().Where(Id.In(keys)).OrderBy(Id).List()`, then `Initialize(order.Lines)` of each
  order (the sample maps `BatchSize(25)`).
- **F**: the same criteria with `.Fetch(OrderAssociations.Lines)`.
- **G**: `Get(id, OrderAssociations.Lines)` of one order that is not in the session.

for M in {10, 100} and N in {10, 100}. The scripted database answers each children statement with the
rows of exactly the owner keys the statement bound (a binder that remembers the last key and the last
array), so batching and fetching read what a real database would return. The driver's own bytes are
**in** the numbers (72 B a child), exactly as they are in the hand-written code; they are also measured
alone ("driver" row) rather than subtracted. Bytes per child are `(N=100 − N=10) / (M × 90)`, so what a
call costs whatever it loads is out of it; the probe's bytes agree with the benchmarks' within 5%
(L 100 × 100: 6,427 KiB probe, 6,323 KB benchmark; F: 8,975 and 8,858; L 100 × 10: 714 and 749).

The attribution (`ReadAllocationReport`, `[Explicit]`, reaches the session's private trackers through
`[UnsafeAccessor]`, so a rename breaks it and not the gate) runs each phase alone on a session of its
own over the same scripted rows, as the smallest of three, and the table must add up to the public total:
at 100 × 100 the phases add to within 0.5% of the measured load, before and after.

## Step 1: where the bytes are

Bytes **per child** at 100 owners × 100 children (10,000 rows), on `4b13012` (before) and on the head
(after). "Stage + publish" are two rows split by the phases measured alone: staging
= `StageOnly` − driver − entity, publishing = `StageAndPublish` − `StageOnly`; the entity is
`Materialize` (no staging) − driver − publishing.

| Phase | F before | L before | F after | L after | Verdict |
|---|---:|---:|---:|---:|---|
| Reading the row: the driver's strings (description) | 72.0 | 72.0 | 72.0 | 72.0 | inherent to the driver; the hand-written code allocates the same |
| The entity (`OrderLine`: the object, its `LazyRef`, hydration allocates nothing else) | 88.0 | 88.0 | 88.0 | 88.0 | inherent to a tracked ORM (a hand-written record is about 56) |
| Snapshot, entry arrays, identity map: the publication | 350.3 | 350.3 | 106.3 (F) | see below | inherent in kind (82 B of arrays and 36 B of dictionary an entry would take exactly); **avoidable in growth**: 3.3 times the slots by doubling → reserved once |
| The staging set | 343.6 | 83.6 | 87.0 (F) | see below | inherent in kind (every child must be held until the call succeeds, 80 B an entry); **avoidable in growth**: a list and dictionary doubling → chunks and an index table |
| Stage + publish, together (measured as one) | 693.9 | 433.9 | 193.3 | 217.8 | the two rows above; **this is the row that made F heavier than L: +260 B/child** |
| Grouping by owner (`GroupedEntityList`: one `List` a group, doubling) | 22.0 | 22.0 | 22.0 | 22.0 | avoidable, not small (see the end) |
| The copy without deleted children (`WithoutRemoved`) | 9.0 | 9.0 | 0 | 0 | **avoidable, removed**: a second list and a boxed enumerator per owner |
| Filling the bags (snapshot of the members + the bag's own list) | 16.8 | 16.8 | 8.2 | 8.2 | the snapshot (8 B) is inherent to `DeleteOrphans`; the copy was **avoidable, removed** |
| The owners (their entity, snapshot, bag, strings; 100 owners over 10,000 children) | 12.9 | 12.9 | 7.3 | 7.3 | inherent |
| Statements, commands, keys, the call's own objects | ≈ 4 | ≈ 3.5 | ≈ 4.4 | ≈ 4 | residual of the table against the measured total |
| **Total per row, whole load at 100 × 100** | **919.0** | **658.1** | **395.2** | **418.8** | measured: 9,189,712 / 6,581,048 / 3,952,488 / 4,188,336 B ÷ 10,000 |

For L after, stage + publish (four calls of 25 owners, each published before the next) is measured as
one row, 217.8 B, because its four publications reserve four times; F's single publication reserves
once, 193.3 B. The table's "after" columns are the sums of the rows measured on the final code, except
the copy without deleted children, which the "before" columns show as 9.0 and the final probe, which
mirrors the final code, shows as 0 (an index loop over the list, no allocation when nothing was
deleted); the public totals confirm it.

**By owner (G and L at 10 children, scripted).** Bytes per child at 100 owners: L 650.0 → 405.8, F
916.4 → 381.3, G 806.3 → 410.6. G is one owner and 10 or 100 children, one statement and no grouping;
phases at 1 × 100 before: driver 72, stage + publish 697.8 (after the driver), the copy 9.0, bag fill
16.8, the owner 22.6, plus the result list's own doubling; after: stage + publish 313.3, the copy 0, bag
fill 8.2, the owner 21.4.

### Which rows made F heavier than L

Only one: **the staging set and the publication of the staged rows**, +260 B per child (693.9 against
433.9, before). The other rows are identical: the same grouping, the same copy, the same bag fill, the
same owners. Two causes inside it, both growth policy and not data:

1. **The set held 10,000 entries in a `List<Staged>` (80 B an entry) and a `Dictionary<TId, int>`
   (32 B an entry), growing by doubling to 16,384 slots**: more than three times what they hold in arrays
   allocated (and most of them large-object-heap garbage), once per fetch. Batched lazy loading closes its set after each call and the next call reuses
   the capacity, so its four sets of 2,500 pay for 4,096 slots, once.
2. **The publication added the 10,000 entries one by one into an entry table (five parallel arrays and
   a dictionary) that doubled through every size** (4, 8, ... 16,384): 350 B an entry, for lazy
   loading as well.

The note's guesses were checked and are not the cause: the one 100-key grouping (`KeyBatch`, the 100
group lists) allocates 22 B a child in F and in L alike, and `CallStaging` keeps a list of the sets of
the call (a few bytes per call).

## Step 2: what was removed

One change per commit, no public API, no change of SQL, statement count, round trips, result order or
of what a failed call leaves tracked. Each pin failed first, with the message in the commit; every
existing test is green and unedited (the stubs of the tests' loaders only changed their return type, with the ownership types of review round 1).

1. **`1f5d1a2`: the publication reserves its room once.** `EntityEntryTable.Reserve(n)` grows the
   arrays and the identity map to what the set needs (or twice what they hold, whichever is more, so
   many small publications still grow geometrically) before the staged entries are added. Per child at
   100 owners: L 650.0 → 486.1, F 916.4 → 663.1, G 806.3 → 609.5. Red first: the pins of that
   commit fail without the call ("Expected to be within 8 of 486,1").
2. **`1394832`: the staging set stores rows in chunks and finds identifiers through an index table.**
   Chunks of 4, 8, ... 256, then 512 rows, never copied; a table of entry indexes (power-of-two,
   linear probing, grown at 3/4 load) instead of a `Dictionary`; both kept by `Close`, as the list and
   dictionary were (reuse across calls is not new; the gain is on a session's first call). `StagedEntitiesTests` (new, 13 cases): row order and lookup across every chunk boundary
   (1, 4, 5, 507, 508, 509, 5,000 rows), a closed set is empty and reusable, a closed set lets go of its
   entities (a `WeakReference` dies), a duplicate identifier is refused, a second `Open` throws and
   keeps the set. Per child at 100 owners: L 486.1 → 421.8, F 663.1 → 397.3, G 609.5 → 426.6. The test
   "a fetch allocates no more per child than batched lazy loading, within 16 B" was red before it
   ("Expected to be less than or equal to 502,1 ... but received 663,1").
3. **`7aee098`: the list a collection read is kept as it is when no child was deleted.** The session
   copied every owner's children into a second list through the interface's enumerator (boxed) to leave
   out the deleted ones; it now scans the list by index and copies only when one was deleted (L 421.8
   → 413.8, F 397.3 → 389.3, G 426.6 → 418.6).
4. **`ba79433`: a bag adopts the `List` a load read.** The loaders hand each bag a list no other holds
   (a batch gives each owner its own, a fetch too, a single read returns a fresh one), so
   `PersistentBag.Fill` no longer copies it (L 413.8 → 405.8, F 389.3 → 381.3, G 418.6 → 410.6).

### Review round 1 (two commits: the staging set and its index; the ownership of the loaded list with the probe's cleanups and these notes)

- **A regression of commit 2: more than 11,772 staged rows threw `OverflowException`.** The chunk
  allocation shifted `4 << chunk` without bound, so at chunk 29 (the chunk that starts at row 508 + 22
  × 512 = 11,772) the size was `int.MinValue`; a plain `List()` outside a transaction stages its rows,
  so any query of more than 11,772 rows broke. Red first: `KeepsEveryStagedEntityInRowOrder...` with
  11,773, 20,000 and 100,000 rows ("OverflowException: Arithmetic operation resulted in an overflow";
  11,772 passed), and `ReadVolumeTests` (a criteria `List` of 12,000 orders over the scripted driver
  returns and tracks 12,000 entities). Fixed: the size of a chunk is `FirstChunkSize << chunk` only while
  the chunks grow, the largest after. Same class of mistake checked: `Locate` (index / 4 + 1 and
  `beyond / 512` stay in range up to `int.MaxValue`), the index table (its length doubles to at most
  2^30 slots, then refuses with an exception instead of overflowing; its capacity check is a division,
  not a product), `Reserve` (`Length * 2` and `Capacity * 2` overflow to a negative number only above 2^30,
  where `Math.Max` with the room needed gives the latter; a table that large is not reachable),
  `EntityEntryTable.Grow` (`Math.Max(4, Length * 2)` had no needed-size operand, so above 2^30 slots it
  would have shrunk the arrays to 4; it now takes `Math.Max(Count + 1, ...)` as `Reserve` does,
  unreachable in practice).
- **The identifier index is a type of its own**, `StagedIdentifierIndex<TId>`, over an interface that
  reads the identifier of an entry back (`IStagedIdentifiers<TId>`); `StagedEntities` keeps the chunks
  and the call's life cycle. Fibonacci hashing as it is meant (`hash * 2654435769 >> (32 - log2(size))`,
  the shift kept next to the table, the constant named), the load factor named (3/4), duplicates refused
  with `ArgumentException` as a dictionary's `Add` does (the same probe that finds the slot checks for
  the duplicate, so `TryFind` then `Add` is two probes, as on `main`). `Clear` zeroes a table that is
  mostly full and forgets the entries one by one (newest first, so no probe path is broken) when the
  table is mostly empty: after one 10,000-row call a later small call no longer clears 64 KB.
  `StagedIdentifierIndexTests` (9 cases): every identifier with one hash code, negative hash codes, the
  `default` of a struct identifier, an identifier with its own equality, growth across several
  rehashes, a duplicate refused and the index kept, a large set cleared and reopened with fewer or equal
  rows with lookups of the old identifiers missing, a small colliding set in a large table. **Which
  branch of `Clear` each takes:** a set that fills a sixteenth of the table or more is zeroed (the
  10,000-row cases and the five colliding identifiers in eight slots), so those tests did not reach the
  forgetting branch; `AnIndexClearedWhileMostlyEmptyForgetsEntryByEntryAndStartsAgainFromZero` does
  (4 colliding identifiers in a table of 16,384 slots, cleared, then new ones indexed from position
  zero and found, the old ones missing). Mutation: replacing the forgetting loop's `_slots[slot] = 0`
  fails exactly that test ("ArgumentOutOfRangeException": a stale slot is read back through an entry
  that no longer exists). The duplicate-identifier exception keeps its type, `ArgumentException`, and
  its message and `ParamName` changed (they were the dictionary's); nothing observes them through the
  public API, because the only caller probes with `TryFind` first and a staged key is refused earlier.
  `StagedEntitiesTests` also covers the chunk boundaries 3/4, 11/12, 507/508, 1019/1020 and 1531/1532.
- **Retention.** A tracker keeps, until its session is disposed, what its largest staged call needed:
  one slot an entry (identifier, entity reference and snapshot: 80 B for an `OrderLine`, 8 to 16 B for
  a small entity) plus the table (4 B a slot, 6.5 B a row at 10,000 rows, 13 B a row on the first
  call including the table's own growth). `main` retained its list and dictionary the same way. A
  pin (`StagedEntitiesAllocationTests`) shows a closed set staging the same number of rows again, or
  fewer, allocates 0 B. What this change gains over `main` is on a session's **first** call: the
  list and dictionary it replaced cost 344 B a row at 10,000 rows, the chunks and the table 87 B. (A
  `Dictionary<TId, int>` kept in place of the table would cost about 32 B an entry over primes up to
  17,519 and the sizes before it, by arithmetic about 110 B a row on a first call; not built or
  measured.)
- **List ownership is in the types.** `CollectionLoader.Load` and `LoadAsync`, `ICollectionSource
  .ReadChildren` and `ReadChildrenAsync` return `List<TChild>` with the contract "the caller becomes
  the owner" (a materializer of its own, `EntityRowList`, fills a list nothing else keeps; `EntityList` stays the
  result of the public `List`, whose `ValueTask<IList<T>>` cannot be made from a `ValueTask<List<T>>`), `PersistentBag.Fill`
  and `FillLoaded` take a `List<T>` and always adopt it, and both `as List<T> ?? new List<T>(...)` are
  gone. `ReadOwnershipTests`: owners with no children get lists of their own, by batched lazy loading
  and by fetch (mutation: giving every group one shared list fails it, "Expected to be 0").
- **The explicit report mirrors the product.** Its phase for the check of each owner's list for deleted
  children now mirrors the current code (an index loop, the list kept; only the rare branch where a
  child was deleted copies with `FindAll` instead of the product's loop, and the probe never takes it)
  and shows 0 B, as the product allocates; the bag fill phase is the same code. Counts of runs and the loads of 10 and 100 children
  and owners are named once in `ReadMeter`; the probe's column indexes are named in the row sets.
- **The probe's bytes after the round are those of the table above to within 0.1%** (per child at 100
  owners: L 405.8, F 381.3, G 410.6; the phases of the final code in the table are re-measured): the
  index type costs nothing measurable, and its fixed cost per call is 40 B. The time gate was **not**
  re-run for the round: its changes do not touch a path the gate measured (the chunk size and the
  ownership types) beyond the index's hashing, which was not measured separately.

## Step 3: the pins

`tests/Torpor.Allocations.Tests/ReadAllocationTests.cs`, through public seams only (`Query`, `Fetch`,
`List`, `Get`, `Initialize`), over the scripted database, one at a time, tiered compilation off, with
the tolerance policy of the write pins (8 B, absolute, per child; the two target frameworks differ by
less than 1 B here):

- batched lazy, bytes per child at 100 owners: 405.8 B;
- fetch, bytes per child at 100 owners: 381.3 B;
- `Get(id, association)`, bytes per child: 410.6 B;
- a fetch allocates at most 16 B more per child than batched lazy loading, at 10 and at 100 owners
  (it allocates 24.5 B **less** at 100 and the same at 10);
- a staging set that was closed stages the same number of rows again, or fewer, allocating 0 B
  (`StagedEntitiesAllocationTests`, through the internal type, exact).

When a mapping gains a column the snapshot and the entity grow and the three absolute pins move:
re-measure with `ReadAllocationReport` and update them, do not widen the tolerance; each message says
so. Anything that reaches private members (`ReadProbeSession`, the phase table, the replica of
`WithoutRemoved`, the stand-in loader) is in the explicit report only.

## The gate

Base `4b13012` (today's `main`), head `ba79433` (before review round 1), each a full `scripts/run-benchmarks.sh` in its own
worktree, rounds alternating base, head, head, base (decided before the first):

```bash
scripts/run-benchmarks.sh --filter '*ChildrenOfOneBenchmarks.Torpor*' '*ChildrenOfManyBenchmarks.Torpor*' \
  '*GetByIdBenchmarks.Torpor*' '*LoadManyByIdBenchmarks.Torpor*' '*CleanFlushBenchmarks.Torpor*' \
  '*CleanFlushMatrix*' --launchCount 1 --warmupCount 5 --iterationCount 12
```

**Allocation** (BenchmarkDotNet's figure, identical between the two rounds of a side to 0.1%):

| Row | base | head |
|---|---:|---:|
| (b) M=10, N=10 `Torpor` / `TorporFetch` | 112.1 / 112.1 KB | 65.2 / 65.1 KB |
| (b) M=10, N=100 | 739.3 / 739.3 KB | 390.3 / 390.3 KB |
| (b) M=100, N=10 | 749.5 / 941.4 KB | 560.0 / 530.1 KB |
| (b) M=100, N=100 | 6,323.0 / 8,857.8 KB | 3,986.3 / 3,741.5 KB |
| (a) N=10 `Torpor` / `TorporFetch` | 16.5 / 18.0 KB | 12.1 / 13.4 KB |
| (a) N=100 | 86.0 / 87.5 KB | 46.7 / 48.1 KB |
| `GetById.Torpor` (control) | 5.1 KB | 5.1 KB |
| `LoadManyById.Torpor` Count=10 (control) | 25.14 KB | 25.14 KB |
| `CleanFlushBenchmarks`, `CleanFlushMatrix` (controls) | no allocation reported | no allocation reported |

No row allocates more. The controls did not move.

**Time.** P50 per round in ms (a row is 1 or 2 round trips, or 5 for lazy loading at 100 owners, to a
container behind Docker Desktop's VM: on this machine a statement costs several milliseconds, far above
note 0011's sandbox, so the rows are dominated by round trips and not by what changed). Rounds in run
order: the four rounds of the first gate (base, head, head, base) and rounds 3 to 6 of the (b) rows only
(head, base, base, head, then base, head, head, base; run after the first gate to check the rows below),
six rounds a side for (b), two for the rest. "Head vs base" is the median of the head's rounds over the
base's.

| Row | base rounds | head rounds | head vs base |
|---|---|---|---:|
| (b) M=10, N=10 `Torpor` | 1.29 / 0.794 / 0.786 / 0.792 / 0.788 / 0.796 | 0.786 / 0.781 / 0.733 / 0.807 / 0.781 / 0.795 | -1.3% |
| (b) M=10, N=10 `TorporFetch` | 0.793 / 0.811 / 0.786 / 0.793 / 0.785 / 0.806 | 0.781 / 0.781 / 0.757 / 0.826 / 0.786 / 0.824 | -1.2% |
| (b) M=10, N=100 `Torpor` | 21.1 / 18.4 / 17.8 / 17.6 / 17.9 / 17.6 | 21 / 20.9 / 17.8 / 21 / 17.9 / 17.8 | +9.0% |
| (b) M=10, N=100 `TorporFetch` | 20.9 / 18.7 / 17.8 / 18.1 / 18.1 / 17.8 | 21.1 / 20.8 / 18.1 / 20.8 / 17.9 / 17.4 | +7.7% |
| (b) M=100, N=10 `Torpor` | 87.2 / 83.7 / 82.9 / 82.6 / 84.1 / 83.8 | 86.4 / 89 / 80.3 / 84 / 86.1 / 84.3 | +1.7% |
| (b) M=100, N=10 `TorporFetch` | 33.7 / 33.2 / 32.8 / 33.1 / 35.8 / 34 | 34.7 / 36.6 / 31.8 / 32.5 / 33.9 / 32.9 | -0.1% |
| (b) M=100, N=100 `Torpor` | 100 / 86.8 / 88 / 89.7 / 86.5 / 86.5 | 93.3 / 93 / 91.1 / 90.9 / 87.5 / 86.1 | +4.2% |
| (b) M=100, N=100 `TorporFetch` | 36.9 / 30.3 / 31.6 / 32.7 / 33.2 / 29.2 | 33.9 / 31.9 / 32.9 / 33.6 / 34.3 / 34.5 | +5.0% |
| (a) N=10 `Torpor` / `TorporFetch` | 0.654 / 0.678; 0.652 / 0.697 | 0.659 / 0.663; 0.654 / 0.665 | -0.7% / -2.2% |
| (a) N=100 `Torpor` / `TorporFetch` | 0.721 / 0.744; 0.720 / 0.745 | 0.751 / 0.750; 0.756 / 0.757 | +2.5% / +3.2% |
| `GetById.Torpor` (control) | 0.328 / 0.348 | 0.327 / 0.325 | -3.6% |
| `LoadManyById.Torpor` Count=10 (control) | 3.26 / 3.61 | 3.25 / 3.28 | -4.8% |

The clean-flush rows (controls, code the change does not reach: 46.5 ns for one order on base and 47.1 on
head, +1.3%; the matrix of orders, customers and lines at 1, 100 and 1,000 entities between -4.5% and
+0.1%) did not move beyond the rounds of one side.

**Reading.** No time gain is claimed, and none was expected: the rows are round-trip bound, and 100 ×
100 spends 30 to 90 ms in a database that the changed code never touches. **No row got worse beyond the
spread of its own side's rounds**, with two rows to say plainly. (b) M=10, N=100 reads +9% and +7.7%
because three of the head's six rounds fell in a slower mode of about 21 ms that the base showed in one
of six (and the rounds of one side differ by up to 19%: 17.6 to 21.1 ms on base); the same row's
allocation fell by 47%, and the slow mode was absent from the last two rounds of both sides. (b) M=100, N=100 `TorporFetch` reads +5.0% (the head's rounds 31.9 to 34.5 against the base's 29.2
to 36.9). The staging set now hashes and probes an index table where a `Dictionary` did; that is
nanoseconds a row against a millisecond a statement, and this machine cannot resolve it. A run on a
quiet machine, or the unit-of-work benchmarks (note 0004's tracker query path), is the way to settle it;
**not measured**.

## What remains, and why

Per child, 381 B in the fetch at 100 owners against 162 B for the hand-written records in the same
probe (161.6, with the same driver strings), by phase:

- **Inherent to a tracked ORM, 194 B (plus the driver's 72)**: the entity (88 B, the hand-written record is 56: +32), the
  snapshot, the entry arrays and the identity map (106 B).
- **Inherent to an all-or-nothing fetch, 87 B**: the staging set holds every child once more (80 B an
  entry, 7 B of index). Lazy loading pays the same per call (84 B before the change, it reused the
  storage).
- **Avoidable, not small** (the input of a later task):
  1. **Stage into the entry table's own arrays instead of a separate set, about 80 B a child (21%).**
     The staged rows would be written past the table's `Count` and registered on publish; no copy.
     It touches `EntityEntryTable`, `StagedEntities` and `EntityTracker.Stage`/`PublishValidated`, and
     it has a hazard the separate set does not: an `Add` of another entity while a call is staging
     would write where the staged rows sit (a converter can run a query or an `Add` while a row
     hydrates), so the staged region must move or the table must refuse; ADR-0006, Decision 9 would
     need a sentence.
  2. **The group lists, about 22 B a child at 100 children, 28 at 10.** Each owner's list starts empty
     and doubles (`[]`, 4, 8, ... 128). Sizing needs the rows per owner, which only a pass over the
     rows gives (a counting pass over an array of the rows, then slices), or a hint (the previous
     owner's count). It touches `GroupedEntityList` and `CollectionBatchRequest`.
  3. **The identifier array duplicates the identity map's key (16 B an entry)**, noted in note 0014:
     the entry arrays keep `TId[]` beside a `Dictionary<TId, int>` that has the key too. Dropping the
     array means reading the id back from the entity (the entry keeps the id the entity was tracked
     with on purpose, so a mutated key is still found) or from the dictionary by index; it touches
     `EntityEntryTable` and every `IdAt`.
  4. **The owners: about 730 B an owner** (the order's entity, snapshot, bag and the 4 strings,
     driver included); the bag object and its loader state are inherent, not examined further.
- **Not measured:** Native AOT (the allocations are the same code; the tiering is the JIT's); the
  asynchronous paths (their state machines are per call, not per child, by reading); a child with
  converters, components or nullable columns beyond `OrderLine`'s (an entity with more columns grows the
  entity, the snapshot and the driver's share); tenant-scoped children.

## Reproduce

```bash
# the attribution tables, no database (net10.0 and net11.0 give the same bytes within a few)
dotnet test --project tests/Torpor.Allocations.Tests -c Release -f net10.0 \
  --treenode-filter "/*/*/ReadAllocationReport/*" -- --output Detailed   # [Explicit]: prints to stderr
dotnet test --project tests/Torpor.Allocations.Tests -c Release           # the pins
dotnet test --project tests/Torpor.Tests -c Release                       # StagedEntitiesTests, EntityEntryTableTests

# the gate: base and head in two worktrees, alternating base, head, head, base
git worktree add ../torpor-base 4b13012
```
