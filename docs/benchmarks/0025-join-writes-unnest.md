# Benchmark 0025: join writes in one unnest statement against the batch (#202)

Is one statement with typed arrays measurably faster than the batch a flush sends for the links of a
many-to-many ([ADR-0035](../adr/0035-many-to-many-collections.md)), with no regression on 1 to 5
rows? The sections up to the tables are measurements by hand, made with nothing under `src/`
changed; "Through the flush, as built", at the end, measures what was built.

Measured on 2026-12-24. **Development notes, not a public claim.**

## Recommendation

What was built took other thresholds, from the flush itself: deletes from 7 rows and inserts from 10
(see "Through the flush, as built").

The rule of the issue: build it only if it is measurably faster at the larger sizes and shows no
regression on 1 to 5 rows.

**Not as a replacement at every size.** One statement is slower at 1 and 2 rows: insert +19.5%
and +11.1%, delete +51.5% and +9.4%.

**Yes with a threshold**, counted in rows of the same kind for one join table. Below it the flush keeps
the batch, so small flushes do not change.

- **Delete: from 5 rows.** Faster at 5 (-14.4%), 10 (-37.9%), 100
  (-57.7%) and 1,000 (-78.6%), and on every other shape measured. 3 and
  4 rows were not measured.
- **Insert: the rule does not fix a number.** With `long` keys the only size that counts as faster is
  1,000 (-28.9%). 10 (-12.8%) and 100 (-25.0%) are not
  distinguishable, because single rounds went the other way (-21.2% to +2.5% and
  -32.4% to +7.8%). At 100 the three other shapes are faster (-26.6%,
  -28.9%, -32.2%), and at 10 the tenant shape is (-19.3%).
  A threshold of 10 rows would be a judgement from the medians: no slowdown was measured from 5 rows
  up, but the gain between 10 and 1,000 rows is not established for `long` keys.

The gain in a whole flush is smaller than between the hand-written pair. As an estimate (the difference
by hand against the Torpor flush), at 1,000 rows it is +28.5% of an insert flush and
+78.0% of a delete flush; at 100 rows +24.1% and
+56.0%. An implementation also has to build the arrays from its queued writes, which
was not measured.

## What the check of deleted rows costs

A pairwise delete that finds no row must name its owner. Two forms keep that:

- **Positions**: `DELETE ... USING unnest($1, $2) WITH ORDINALITY AS v(...) ... RETURNING v.ord`. The
  missing position gives the owner.
- **Count**: `DELETE ... WHERE (...) IN (SELECT * FROM unnest($1, $2))`, compare the affected rows, and
  only on a mismatch roll back and run the positions form to find the owner.

On the normal path, returning positions shows no cost up to 100 rows (against the count: from
-3.5% at 2 rows to +3.7% at 100, medians). At 1,000 rows on the small
table it is +45.7% (4.17 ms against 6.07 ms); on the
large table the two are 2.72 ms (positions) and 2.81 ms (count). The
positions form needs no second statement, and no savepoint inside a transaction the caller opened.

## The plan depends on the size of the join table

`EXPLAIN` of both unnest deletes with bound arrays, on the `long` tables in the sizes of the
benchmark:

| Links in the statement | Rows in the small table | Small table, positions | Small table, count | About 200,000 rows, both forms |
|---:|---:|---|---|---|
| 10 | 10,320 | nested loop, primary key index | nested loop, primary key index | nested loop, primary key index |
| 100 | 13,200 | hash join, sequential scan, hashes the array | hash semi join, sequential scan, hashes the array | nested loop, primary key index |
| 1,000 | 42,000 | hash join, sequential scan, hashes the join table | hash join, sequential scan, hashes the array | nested loop, primary key index |

The count form removes duplicates from the array with a `HashAggregate` in every one of these plans
but one: at 100 links on the small table it runs a semi join and needs none. At 1,000 links on the
small table the positions form builds its hash over the 42,000 rows of the join table and the count
form over the array. That is the likely reason for the +45.7% above; it was not proven.

So the delete figures at 100 and 1,000 rows in the main tables read the whole of a small table, and
the large-table case was added for the other plan: -82.1% at 100 rows and -90.7% at 1,000, against
-57.7% and -78.6% on the small one. A join table larger than about 242,000 rows was not timed.

The plans were taken apart from the timed runs, on PostgreSQL 17.11 (`postgres:17-alpine`, default
settings), with `psql`. The tables are the ones `KeyPairLayout<long>` creates and seeds. For each
size (`rows` is 10, 100 or 1000; `large` is 0 or 1):

```sql
TRUNCATE join_bench_long_links;
INSERT INTO join_bench_long_links
SELECT o, t FROM generate_series(2000, 2099) AS o CROSS JOIN generate_series(0, 99) AS t;
INSERT INTO join_bench_long_links
SELECT o, t FROM generate_series(2100, 4099) AS o CROSS JOIN generate_series(0, 99) AS t
WHERE :large = 1;
INSERT INTO join_bench_long_links
SELECT o, t FROM generate_series(0, 31) AS o CROSS JOIN generate_series(0, :rows - 1) AS t;
VACUUM ANALYZE join_bench_long_links;

PREPARE positions(bigint[], bigint[]) AS
DELETE FROM join_bench_long_links AS j USING unnest($1, $2) WITH ORDINALITY AS v(owner_id, target_id, ord)
WHERE j.owner_id = v.owner_id AND j.target_id = v.target_id RETURNING v.ord;
PREPARE counted(bigint[], bigint[]) AS
DELETE FROM join_bench_long_links WHERE (owner_id, target_id) IN (SELECT * FROM unnest($1, $2));

SELECT array_agg(0::bigint) AS owners, array_agg(n::bigint) AS targets
FROM generate_series(0, :rows - 1) AS n \gset
EXPLAIN (COSTS OFF) EXECUTE positions(:'owners', :'targets');
EXPLAIN (COSTS OFF) EXECUTE counted(:'owners', :'targets');
DEALLOCATE ALL;
```

## Other shapes

Measured at 10 and 100 rows: `Guid` keys; many owners with 2 links each; a composite key with a shared
tenant column, primary key `(tenant_id, owner_id, target_id)`. Deletes are faster in all six cases.
Inserts are faster in four and not distinguishable for `Guid` keys and many owners at 10 rows.

## Native enum keys and a data source without arrays

Checked for working only, not timed.

| Case | Result |
|---|---|
| Native enum key column, `text[]` parameter | fails, `42804` (column is of the enum type, expression is `text`) |
| `text[]` parameter, each element cast to the enum in the `SELECT` (insert only) | works |
| Parameter with `DataTypeName` set to `<enum>[]` | works, for insert and for the checked delete |
| Data source built without `EnableArrays()` | fails, `InvalidCastException` (writing `long[]` is not supported) |

## Method

- **One machine, PostgreSQL beside the benchmark**, so there is almost no network latency.
  Neoverse-V2, 4 CPUs, 7 GB of RAM; PostgreSQL 17.12 in a container (`postgres:17-alpine`, 2 CPUs, 2 GB,
  `max_wal_size=4GB`, `checkpoint_timeout=30min`, `fsync` on); .NET 10.0.16; Npgsql 11.0.0;
  BenchmarkDotNet 0.15.8, 10 warmup and 40 measured iterations, one invocation per iteration, 32
  operations per invocation, each on owners of its own.
- **No gain from fewer round trips is claimed.** Both sides make the same trips: one for an insert, and
  the same transaction handling around a delete.
- **Today**, by hand, is what the PostgreSQL statement log shows a flush sending: inserts of 2 rows or
  more as one batch with no explicit transaction (no write is checked, and the batch is atomic); deletes
  of 2 rows or more as `BEGIN`, the batch, `COMMIT`; one row as one autocommit command. Nothing is
  prepared, on either side. The unnest contenders use the same rules.
- The hand-written contenders rent one pooled connection for each operation and return it, inside the
  measured time, the reset of the connection included. The Torpor contender is a real flush of a
  session that added or cleared that many tags of one course. It prepares 32 sessions before the
  measured time, each holding its own connection for the iteration; loading the entities and
  releasing the connections are outside it.
- **Table state.** Before each iteration, outside the measured time and the same way for every
  contender: the join table is truncated, 10,000 filler rows are put back, the links to delete are
  added (none for inserts), and the table is vacuumed and analyzed. Autovacuum is off on these tables.
  The large-table case loads about 200,000 rows once and only adds the links to delete and vacuums.
- The rows in the database, and the detection of a missing link with the right owner, were verified
  before measuring (`JoinWriteVerification`).
- **Noise.** 8 rounds in ABBA order, one process per side: Torpor, batch, unnest, and the control, which
  is the batch built a second time in its own worktree. Nothing else ran on the machine. A row counts as
  faster or slower only if the difference of the medians is larger than the control's and every round has
  the same sign. The control's medians stay within a few percent; single rounds of it moved much more
  (see "Control per round"), so "not distinguishable" at a small gain does not mean no gain.
- Table sizes during the deletes: 10,000 filler rows plus 32 times `Rows` links (13,200 at 100 rows,
  42,000 at 1,000), the sizes the `EXPLAIN` above used.
- The benchmark host now also registers the two join mappings of the Torpor contender beside those of
  the other benchmarks; the effect on their figures was not measured.
- Reproduce, per round: with `TORPOR_BENCH_PG` set, run
  `dotnet run --project benchmarks/Torpor.Benchmarks -c Release -- --filter <contender> --artifacts <dir>`
  once per side, one after the other: the Torpor methods, the batch methods, the unnest methods, and
  the batch methods again in a second worktree (the control). Reverse the order on every even round, do
  8 rounds, and apply the verdict rule above to the medians and the per-round ratios. The
  `OperationsPerInvoke` attribute that makes BenchmarkDotNet print figures per operation was added
  after the measurement; the published figures were divided by 32 by hand, which is the same figure.
  Measured at `6c4d222` (a commit of the branch of #202, not in main after the squash).

## Design questions for an implementation

Named here, not designed.

1. **Order of statements against the other writes of the flush.** Which join writes may be merged into
   one statement without passing a write that depends on them.
2. **Grouping.** Per collection, or per join table and write kind across owners; what the threshold
   counts.
3. **The check of deleted rows.** From a returned position to the owner; the same pair twice in one
   statement; the order in which one statement locks rows against the order of the commands today.
4. **Telemetry.** A statement event today is one link; a merged statement is many.
5. **Fallback.** A data source without arrays, native enum keys, and key types that cannot be array
   elements or that `unnest` would flatten (not measured here). Also not measured: automatic preparation,
   where a generic plan may differ.

## Tables

Rounds: 8. Times and allocations are per operation (the measured invocation divided by 32).

### Insert: batch against unnest (decides)

| Shape | Rows | Batch P50 | Unnest P50 | Difference | Per round | Control | Control per round | Batch allocated | Unnest allocated | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| LongKeys | 1 | 243.3 μs | 290.7 μs | +19.5% | +8.3% to +37.5% | -1.5% | -15.6% to +33.9% | 2,101 B | 2,429 B | slower |
| LongKeys | 2 | 314.0 μs | 348.9 μs | +11.1% | +2.5% to +24.6% | +2.2% | -4.1% to +10.0% | 2,833 B | 2,441 B | slower |
| LongKeys | 5 | 498.8 μs | 465.6 μs | -6.7% | -17.2% to +3.5% | +0.5% | -6.0% to +15.4% | 4,777 B | 2,493 B | not distinguishable |
| LongKeys | 10 | 719.1 μs | 627.2 μs | -12.8% | -21.2% to +2.5% | +7.1% | -6.4% to +37.6% | 8,121 B | 2,571 B | not distinguishable |
| LongKeys | 100 | 4.32 ms | 3.24 ms | -25.0% | -32.4% to +7.8% | +5.4% | -7.9% to +23.8% | 67.3 KB | 4,013 B | not distinguishable |
| LongKeys | 1,000 | 39.23 ms | 27.91 ms | -28.9% | -36.5% to -10.3% | +3.0% | -9.9% to +11.5% | 654.4 KB | 18.0 KB | faster |

### Delete: batch against unnest with returned positions (decides)

| Shape | Rows | Batch P50 | Unnest P50 | Difference | Per round | Control | Control per round | Batch allocated | Unnest allocated | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| LongKeys | 1 | 171.7 μs | 260.1 μs | +51.5% | +42.8% to +142.0% | -1.5% | -9.1% to +10.0% | 2,155 B | 2,704 B | slower |
| LongKeys | 2 | 296.4 μs | 324.1 μs | +9.4% | +7.7% to +12.0% | +0.6% | -4.4% to +6.7% | 3,188 B | 3,012 B | slower |
| LongKeys | 5 | 384.9 μs | 329.3 μs | -14.4% | -22.0% to -8.8% | -0.5% | -5.0% to +5.8% | 5,127 B | 3,065 B | faster |
| LongKeys | 10 | 535.6 μs | 332.8 μs | -37.9% | -46.0% to -35.8% | -0.5% | -11.1% to +53.2% | 8,468 B | 3,140 B | faster |
| LongKeys | 100 | 3.25 ms | 1.38 ms | -57.7% | -62.3% to -45.2% | -4.1% | -13.1% to +9.3% | 67.7 KB | 4,580 B | faster |
| LongKeys | 1,000 | 28.41 ms | 6.07 ms | -78.6% | -80.3% to -78.1% | -0.4% | -5.9% to +17.1% | 654.8 KB | 18.7 KB | faster |

### Delete: batch against unnest compared by count

| Shape | Rows | Batch P50 | Counted P50 | Difference | Per round | Control | Control per round | Batch allocated | Counted allocated | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| LongKeys | 1 | 171.7 μs | 266.7 μs | +55.3% | +48.1% to +141.1% | -1.5% | -9.1% to +10.0% | 2,155 B | 2,513 B | slower |
| LongKeys | 2 | 296.4 μs | 336.0 μs | +13.4% | +10.8% to +20.6% | +0.6% | -4.4% to +6.7% | 3,188 B | 2,820 B | slower |
| LongKeys | 5 | 384.9 μs | 340.2 μs | -11.6% | -18.6% to +31.0% | -0.5% | -5.0% to +5.8% | 5,127 B | 2,860 B | not distinguishable |
| LongKeys | 10 | 535.6 μs | 345.5 μs | -35.5% | -42.9% to -33.2% | -0.5% | -11.1% to +53.2% | 8,468 B | 2,943 B | faster |
| LongKeys | 100 | 3.25 ms | 1.33 ms | -59.2% | -64.3% to -54.4% | -4.1% | -13.1% to +9.3% | 67.7 KB | 4,383 B | faster |
| LongKeys | 1,000 | 28.41 ms | 4.17 ms | -85.3% | -86.2% to -84.9% | -0.4% | -5.9% to +17.1% | 654.8 KB | 18.4 KB | faster |

### What returning the positions costs: count against positions

| Shape | Rows | Counted P50 | Positions P50 | Difference | Per round | Control | Control per round | Counted allocated | Positions allocated | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| LongKeys | 1 | 266.7 μs | 260.1 μs | -2.5% | -7.7% to +1.3% | -1.5% | -9.1% to +10.0% | 2,513 B | 2,704 B | not distinguishable |
| LongKeys | 2 | 336.0 μs | 324.1 μs | -3.5% | -7.1% to -2.9% | +0.6% | -4.4% to +6.7% | 2,820 B | 3,012 B | faster |
| LongKeys | 5 | 340.2 μs | 329.3 μs | -3.2% | -30.4% to -1.4% | -0.5% | -5.0% to +5.8% | 2,860 B | 3,065 B | faster |
| LongKeys | 10 | 345.5 μs | 332.8 μs | -3.7% | -5.4% to -0.3% | -0.5% | -11.1% to +53.2% | 2,943 B | 3,140 B | faster |
| LongKeys | 100 | 1.33 ms | 1.38 ms | +3.7% | -6.7% to +29.3% | -4.1% | -13.1% to +9.3% | 4,383 B | 4,580 B | not distinguishable |
| LongKeys | 1,000 | 4.17 ms | 6.07 ms | +45.7% | +37.4% to +49.3% | -0.4% | -5.9% to +17.1% | 18.4 KB | 18.7 KB | slower |

### Delete on a join table of about 200,000 rows, positions returned

| Shape | Rows | Batch P50 | Unnest P50 | Difference | Per round | Control | Control per round | Batch allocated | Unnest allocated | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| LongKeys | 100 | 3.20 ms | 573.0 μs | -82.1% | -83.0% to -78.5% | -1.2% | -7.1% to +6.2% | 67.7 KB | 4,569 B | faster |
| LongKeys | 1,000 | 29.14 ms | 2.72 ms | -90.7% | -91.4% to -90.2% | -1.8% | -11.3% to +2.2% | 654.7 KB | 18.6 KB | faster |

### Delete on a join table of about 200,000 rows, compared by count

| Shape | Rows | Batch P50 | Counted P50 | Difference | Per round | Control | Control per round | Batch allocated | Counted allocated | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| LongKeys | 100 | 3.20 ms | 559.1 μs | -82.5% | -83.1% to -81.5% | -1.2% | -7.1% to +6.2% | 67.7 KB | 4,383 B | faster |
| LongKeys | 1,000 | 29.14 ms | 2.81 ms | -90.3% | -91.1% to -89.9% | -1.8% | -11.3% to +2.2% | 654.7 KB | 18.4 KB | faster |

### Shapes, insert

| Shape | Rows | Batch P50 | Unnest P50 | Difference | Per round | Control | Control per round | Batch allocated | Unnest allocated | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| GuidKeys | 10 | 757.2 μs | 647.1 μs | -14.5% | -36.0% to +14.8% | -0.9% | -28.2% to +10.3% | 8,285 B | 2,729 B | not distinguishable |
| GuidKeys | 100 | 4.53 ms | 3.33 ms | -26.6% | -47.5% to -15.2% | -3.0% | -24.1% to -0.8% | 68.9 KB | 5,613 B | faster |
| ManyOwners | 10 | 740.6 μs | 653.1 μs | -11.8% | -33.0% to +25.4% | +1.5% | -13.6% to +21.8% | 8,121 B | 2,568 B | not distinguishable |
| ManyOwners | 100 | 4.46 ms | 3.17 ms | -28.9% | -35.0% to -23.6% | -3.2% | -5.6% to +3.0% | 67.3 KB | 4,009 B | faster |
| Tenant | 10 | 877.1 μs | 708.0 μs | -19.3% | -27.3% to -15.6% | -1.5% | -8.2% to +4.7% | 9,965 B | 2,805 B | faster |
| Tenant | 100 | 4.94 ms | 3.35 ms | -32.2% | -37.9% to -17.8% | -3.3% | -12.7% to +7.8% | 87.4 KB | 5,681 B | faster |

### Shapes, delete with returned positions

| Shape | Rows | Batch P50 | Unnest P50 | Difference | Per round | Control | Control per round | Batch allocated | Unnest allocated | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| GuidKeys | 10 | 556.0 μs | 335.4 μs | -39.7% | -41.6% to -36.5% | -0.8% | -4.6% to +48.0% | 8,628 B | 3,297 B | faster |
| GuidKeys | 100 | 3.41 ms | 1.48 ms | -56.6% | -58.3% to -53.7% | -2.4% | -5.3% to +7.6% | 69.2 KB | 6,177 B | faster |
| ManyOwners | 10 | 547.9 μs | 331.7 μs | -39.5% | -43.5% to -36.6% | -2.2% | -8.1% to +31.2% | 8,465 B | 3,140 B | faster |
| ManyOwners | 100 | 3.24 ms | 1.37 ms | -57.6% | -62.1% to -55.7% | -0.9% | -12.9% to +7.4% | 67.7 KB | 4,585 B | faster |
| Tenant | 10 | 594.0 μs | 362.1 μs | -39.0% | -55.0% to -36.2% | +1.0% | -8.7% to +30.2% | 10.1 KB | 3,180 B | faster |
| Tenant | 100 | 3.65 ms | 1.59 ms | -56.4% | -61.4% to -53.3% | -3.5% | -12.1% to +10.7% | 87.8 KB | 6,063 B | faster |

### The Torpor flush

"Difference" is the batch by hand minus unnest, medians, set against the whole flush. The share is an
estimate: the flush runs on a session that already holds its connection, while each operation by
hand rents and returns one (see "Method"). The pair that decides, batch against unnest, is not
affected.

| Operation | Rows | Flush P50 | Flush allocated | Batch by hand P50 | Batch by hand allocated | Difference (batch - unnest) | Share of the flush |
|---|---:|---:|---:|---:|---:|---:|---:|
| insert | 1 | 355.5 μs | 2,752 B | 243.3 μs | 2,101 B | -47.4 μs | -13.3% |
| insert | 2 | 427.1 μs | 3,944 B | 314.0 μs | 2,833 B | -34.9 μs | -8.2% |
| insert | 5 | 636.9 μs | 6,768 B | 498.8 μs | 4,777 B | 33.2 μs | +5.2% |
| insert | 10 | 883.3 μs | 11.6 KB | 719.1 μs | 8,121 B | 91.9 μs | +10.4% |
| insert | 100 | 4.48 ms | 96.3 KB | 4.32 ms | 67.3 KB | 1.08 ms | +24.1% |
| insert | 1,000 | 39.77 ms | 910.0 KB | 39.23 ms | 654.4 KB | 11.32 ms | +28.5% |
| delete | 1 | 247.2 μs | 2,792 B | 171.7 μs | 2,155 B | -88.4 μs | -35.8% |
| delete | 2 | 378.9 μs | 4,883 B | 296.4 μs | 3,188 B | -27.7 μs | -7.3% |
| delete | 5 | 507.4 μs | 7,393 B | 384.9 μs | 5,127 B | 55.6 μs | +11.0% |
| delete | 10 | 696.5 μs | 11.5 KB | 535.6 μs | 8,468 B | 202.8 μs | +29.1% |
| delete | 100 | 3.35 ms | 85.2 KB | 3.25 ms | 67.7 KB | 1.87 ms | +56.0% |
| delete | 1,000 | 28.63 ms | 789.8 KB | 28.41 ms | 654.8 KB | 22.34 ms | +78.0% |

### P50 of each round

| Operation | Shape | Rows | Contender | R1 | R2 | R3 | R4 | R5 | R6 | R7 | R8 | Mean, median of rounds | Allocated |
|---|---|---:|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| insert | LongKeys | 1 | batch | 245.5 μs | 216.3 μs | 241.1 μs | 224.9 μs | 253.0 μs | 231.8 μs | 267.0 μs | 265.4 μs | 240.1 μs | 2,101 B |
| insert | LongKeys | 1 | control | 237.8 μs | 233.1 μs | 236.7 μs | 258.5 μs | 254.2 μs | 241.8 μs | 357.4 μs | 224.1 μs | 245.4 μs | 2,098 B |
| insert | LongKeys | 1 | unnest | 292.2 μs | 297.4 μs | 282.4 μs | 283.9 μs | 312.4 μs | 286.9 μs | 289.2 μs | 329.6 μs | 290.2 μs | 2,429 B |
| insert | LongKeys | 1 | Torpor | 346.3 μs | 343.5 μs | 313.8 μs | 365.8 μs | 360.6 μs | 360.0 μs | 485.9 μs | 351.0 μs | 357.0 μs | 2,752 B |
| insert | LongKeys | 2 | batch | 304.2 μs | 293.1 μs | 290.4 μs | 315.2 μs | 326.5 μs | 312.8 μs | 342.5 μs | 346.7 μs | 311.0 μs | 2,833 B |
| insert | LongKeys | 2 | control | 298.4 μs | 322.3 μs | 319.4 μs | 311.6 μs | 319.4 μs | 322.8 μs | 328.6 μs | 346.0 μs | 318.3 μs | 2,837 B |
| insert | LongKeys | 2 | unnest | 333.3 μs | 365.3 μs | 346.9 μs | 345.8 μs | 361.5 μs | 327.4 μs | 350.9 μs | 381.2 μs | 346.1 μs | 2,441 B |
| insert | LongKeys | 2 | Torpor | 425.1 μs | 405.4 μs | 368.0 μs | 429.2 μs | 451.5 μs | 604.4 μs | 445.3 μs | 423.9 μs | 426.7 μs | 3,944 B |
| insert | LongKeys | 5 | batch | 484.8 μs | 473.3 μs | 496.3 μs | 501.4 μs | 507.5 μs | 481.8 μs | 575.9 μs | 512.2 μs | 498.0 μs | 4,777 B |
| insert | LongKeys | 5 | control | 455.9 μs | 498.5 μs | 504.3 μs | 491.8 μs | 489.4 μs | 508.3 μs | 664.7 μs | 554.7 μs | 495.6 μs | 4,777 B |
| insert | LongKeys | 5 | unnest | 452.0 μs | 478.2 μs | 453.4 μs | 454.1 μs | 489.7 μs | 447.5 μs | 477.1 μs | 530.0 μs | 467.8 μs | 2,493 B |
| insert | LongKeys | 5 | Torpor | 632.1 μs | 578.8 μs | 562.1 μs | 624.3 μs | 641.6 μs | 848.2 μs | 815.2 μs | 667.2 μs | 639.9 μs | 6,768 B |
| insert | LongKeys | 10 | batch | 706.1 μs | 701.4 μs | 699.5 μs | 748.2 μs | 795.8 μs | 713.1 μs | 725.1 μs | 812.3 μs | 725.6 μs | 8,121 B |
| insert | LongKeys | 10 | control | 709.2 μs | 734.1 μs | 795.9 μs | 736.3 μs | 745.0 μs | 804.6 μs | 997.7 μs | 857.9 μs | 782.5 μs | 8,120 B |
| insert | LongKeys | 10 | unnest | 617.9 μs | 719.0 μs | 593.1 μs | 589.3 μs | 639.2 μs | 607.0 μs | 636.4 μs | 691.4 μs | 629.1 μs | 2,571 B |
| insert | LongKeys | 10 | Torpor | 890.6 μs | 839.9 μs | 769.3 μs | 868.0 μs | 876.0 μs | 939.6 μs | 1.05 ms | 916.0 μs | 886.3 μs | 11.6 KB |
| insert | LongKeys | 100 | batch | 4.33 ms | 4.25 ms | 4.30 ms | 4.21 ms | 4.82 ms | 4.08 ms | 4.43 ms | 4.92 ms | 4.32 ms | 67.3 KB |
| insert | LongKeys | 100 | control | 4.06 ms | 4.60 ms | 4.52 ms | 4.13 ms | 4.44 ms | 5.05 ms | 4.58 ms | 5.44 ms | 4.56 ms | 67.3 KB |
| insert | LongKeys | 100 | unnest | 3.11 ms | 4.58 ms | 3.05 ms | 3.22 ms | 3.26 ms | 3.08 ms | 3.41 ms | 3.79 ms | 3.26 ms | 4,013 B |
| insert | LongKeys | 100 | Torpor | 4.34 ms | 4.26 ms | 4.19 ms | 4.63 ms | 4.82 ms | 4.31 ms | 4.66 ms | 4.76 ms | 4.50 ms | 96.3 KB |
| insert | LongKeys | 1,000 | batch | 38.92 ms | 38.37 ms | 39.81 ms | 38.92 ms | 44.55 ms | 37.98 ms | 39.54 ms | 43.69 ms | 39.30 ms | 654.4 KB |
| insert | LongKeys | 1,000 | control | 37.64 ms | 42.77 ms | 38.64 ms | 38.51 ms | 40.15 ms | 40.63 ms | 41.19 ms | 42.85 ms | 40.57 ms | 654.4 KB |
| insert | LongKeys | 1,000 | unnest | 27.52 ms | 29.45 ms | 26.91 ms | 34.92 ms | 28.30 ms | 26.18 ms | 27.41 ms | 30.71 ms | 27.99 ms | 18.0 KB |
| insert | LongKeys | 1,000 | Torpor | 38.52 ms | 38.71 ms | 37.35 ms | 41.58 ms | 41.41 ms | 38.02 ms | 40.83 ms | 42.65 ms | 39.96 ms | 910.0 KB |
| delete | LongKeys | 1 | batch | 172.2 μs | 176.2 μs | 167.2 μs | 171.2 μs | 173.3 μs | 162.2 μs | 167.6 μs | 179.2 μs | 174.6 μs | 2,155 B |
| delete | LongKeys | 1 | control | 169.8 μs | 178.0 μs | 164.0 μs | 155.7 μs | 168.5 μs | 178.4 μs | 165.4 μs | 183.7 μs | 173.5 μs | 2,155 B |
| delete | LongKeys | 1 | unnest | 257.2 μs | 251.5 μs | 250.6 μs | 253.8 μs | 264.9 μs | 271.6 μs | 405.7 μs | 263.1 μs | 260.6 μs | 2,704 B |
| delete | LongKeys | 1 | unnest, count | 263.0 μs | 272.5 μs | 248.4 μs | 258.4 μs | 280.5 μs | 268.0 μs | 404.2 μs | 265.4 μs | 266.1 μs | 2,513 B |
| delete | LongKeys | 1 | Torpor | 244.5 μs | 238.3 μs | 227.5 μs | 250.0 μs | 251.2 μs | 238.2 μs | 256.7 μs | 259.4 μs | 248.2 μs | 2,792 B |
| delete | LongKeys | 2 | batch | 293.8 μs | 296.1 μs | 287.5 μs | 298.6 μs | 314.3 μs | 285.0 μs | 296.7 μs | 298.2 μs | 295.5 μs | 3,188 B |
| delete | LongKeys | 2 | control | 290.2 μs | 299.5 μs | 293.2 μs | 296.7 μs | 300.4 μs | 304.2 μs | 295.6 μs | 313.8 μs | 297.4 μs | 3,182 B |
| delete | LongKeys | 2 | unnest | 323.7 μs | 320.3 μs | 316.6 μs | 324.6 μs | 338.4 μs | 316.7 μs | 331.2 μs | 334.0 μs | 322.8 μs | 3,012 B |
| delete | LongKeys | 2 | unnest, count | 334.2 μs | 337.6 μs | 331.9 μs | 334.3 μs | 348.4 μs | 329.9 μs | 345.6 μs | 359.5 μs | 333.7 μs | 2,820 B |
| delete | LongKeys | 2 | Torpor | 377.1 μs | 380.7 μs | 367.2 μs | 393.5 μs | 374.8 μs | 374.3 μs | 414.2 μs | 425.1 μs | 379.5 μs | 4,883 B |
| delete | LongKeys | 5 | batch | 384.7 μs | 385.1 μs | 371.8 μs | 389.8 μs | 415.9 μs | 372.7 μs | 384.2 μs | 389.2 μs | 385.4 μs | 5,127 B |
| delete | LongKeys | 5 | control | 372.2 μs | 379.2 μs | 383.0 μs | 382.5 μs | 395.1 μs | 394.2 μs | 371.8 μs | 394.0 μs | 383.8 μs | 5,131 B |
| delete | LongKeys | 5 | unnest | 328.9 μs | 341.5 μs | 324.9 μs | 325.7 μs | 324.6 μs | 329.6 μs | 350.2 μs | 344.0 μs | 326.7 μs | 3,065 B |
| delete | LongKeys | 5 | unnest, count | 339.8 μs | 346.4 μs | 336.1 μs | 340.6 μs | 338.5 μs | 336.8 μs | 503.1 μs | 354.2 μs | 341.8 μs | 2,860 B |
| delete | LongKeys | 5 | Torpor | 493.5 μs | 484.5 μs | 483.4 μs | 525.2 μs | 518.1 μs | 496.6 μs | 522.5 μs | 534.2 μs | 506.4 μs | 7,393 B |
| delete | LongKeys | 10 | batch | 518.3 μs | 541.9 μs | 529.4 μs | 525.9 μs | 620.9 μs | 519.9 μs | 543.9 μs | 542.8 μs | 535.1 μs | 8,468 B |
| delete | LongKeys | 10 | control | 522.8 μs | 522.8 μs | 549.3 μs | 517.2 μs | 552.2 μs | 542.7 μs | 515.3 μs | 831.3 μs | 535.8 μs | 8,476 B |
| delete | LongKeys | 10 | unnest | 327.7 μs | 346.5 μs | 328.4 μs | 324.9 μs | 335.6 μs | 330.1 μs | 349.2 μs | 342.8 μs | 334.1 μs | 3,140 B |
| delete | LongKeys | 10 | unnest, count | 339.5 μs | 347.5 μs | 343.5 μs | 336.2 μs | 354.7 μs | 339.0 μs | 361.8 μs | 362.4 μs | 346.9 μs | 2,943 B |
| delete | LongKeys | 10 | Torpor | 687.5 μs | 617.8 μs | 672.2 μs | 761.4 μs | 697.3 μs | 695.7 μs | 701.1 μs | 745.1 μs | 695.9 μs | 11.5 KB |
| delete | LongKeys | 100 | batch | 3.17 ms | 3.21 ms | 2.99 ms | 3.55 ms | 3.44 ms | 3.18 ms | 3.31 ms | 3.29 ms | 3.26 ms | 67.7 KB |
| delete | LongKeys | 100 | control | 3.00 ms | 3.12 ms | 3.11 ms | 3.09 ms | 3.24 ms | 3.47 ms | 3.03 ms | 3.46 ms | 3.12 ms | 67.7 KB |
| delete | LongKeys | 100 | unnest | 1.35 ms | 1.37 ms | 1.42 ms | 1.34 ms | 1.38 ms | 1.35 ms | 1.81 ms | 1.43 ms | 1.37 ms | 4,580 B |
| delete | LongKeys | 100 | unnest, count | 1.29 ms | 1.47 ms | 1.35 ms | 1.27 ms | 1.32 ms | 1.31 ms | 1.40 ms | 1.33 ms | 1.33 ms | 4,383 B |
| delete | LongKeys | 100 | Torpor | 3.38 ms | 3.20 ms | 3.14 ms | 3.58 ms | 3.55 ms | 3.29 ms | 3.32 ms | 3.79 ms | 3.36 ms | 85.2 KB |
| delete | LongKeys | 1,000 | batch | 27.91 ms | 27.75 ms | 27.99 ms | 29.32 ms | 30.12 ms | 27.87 ms | 28.83 ms | 29.71 ms | 28.55 ms | 654.8 KB |
| delete | LongKeys | 1,000 | control | 26.72 ms | 28.20 ms | 27.89 ms | 27.60 ms | 28.83 ms | 32.62 ms | 28.47 ms | 28.40 ms | 28.33 ms | 654.7 KB |
| delete | LongKeys | 1,000 | unnest | 5.80 ms | 6.07 ms | 6.14 ms | 5.76 ms | 6.21 ms | 5.63 ms | 6.20 ms | 6.07 ms | 6.07 ms | 18.7 KB |
| delete | LongKeys | 1,000 | unnest, count | 4.19 ms | 4.11 ms | 4.23 ms | 4.09 ms | 4.16 ms | 3.99 ms | 4.17 ms | 4.42 ms | 4.17 ms | 18.4 KB |
| delete | LongKeys | 1,000 | Torpor | 28.10 ms | 28.04 ms | 27.62 ms | 28.80 ms | 30.70 ms | 29.95 ms | 28.47 ms | 30.58 ms | 28.65 ms | 789.8 KB |
| insert | GuidKeys | 10 | batch | 748.2 μs | 749.6 μs | 752.6 μs | 725.7 μs | 795.8 μs | 761.8 μs | 1.03 ms | 1.04 ms | 762.5 μs | 8,285 B |
| insert | GuidKeys | 10 | control | 743.7 μs | 769.9 μs | 742.3 μs | 728.1 μs | 877.6 μs | 753.2 μs | 937.3 μs | 747.3 μs | 751.8 μs | 8,285 B |
| insert | GuidKeys | 10 | unnest | 615.9 μs | 690.3 μs | 630.4 μs | 833.4 μs | 617.1 μs | 634.0 μs | 660.2 μs | 678.7 μs | 647.9 μs | 2,729 B |
| insert | GuidKeys | 100 | batch | 4.50 ms | 4.56 ms | 4.44 ms | 4.22 ms | 4.75 ms | 4.46 ms | 4.79 ms | 6.29 ms | 4.54 ms | 68.9 KB |
| insert | GuidKeys | 100 | control | 4.32 ms | 4.43 ms | 4.37 ms | 4.19 ms | 4.47 ms | 4.19 ms | 4.63 ms | 4.77 ms | 4.41 ms | 68.9 KB |
| insert | GuidKeys | 100 | unnest | 3.15 ms | 3.52 ms | 3.35 ms | 3.58 ms | 3.30 ms | 3.06 ms | 3.56 ms | 3.30 ms | 3.35 ms | 5,613 B |
| insert | ManyOwners | 10 | batch | 738.8 μs | 705.2 μs | 742.5 μs | 713.2 μs | 788.5 μs | 717.9 μs | 1.02 ms | 896.1 μs | 740.6 μs | 8,121 B |
| insert | ManyOwners | 10 | control | 716.9 μs | 720.9 μs | 746.3 μs | 710.7 μs | 757.9 μs | 874.4 μs | 879.0 μs | 836.0 μs | 755.0 μs | 8,121 B |
| insert | ManyOwners | 10 | unnest | 607.4 μs | 643.1 μs | 614.3 μs | 894.4 μs | 667.1 μs | 601.4 μs | 682.2 μs | 663.0 μs | 655.6 μs | 2,568 B |
| insert | ManyOwners | 100 | batch | 4.35 ms | 4.36 ms | 4.28 ms | 4.36 ms | 4.56 ms | 4.57 ms | 4.85 ms | 5.10 ms | 4.48 ms | 67.3 KB |
| insert | ManyOwners | 100 | control | 4.23 ms | 4.33 ms | 4.28 ms | 4.17 ms | 4.38 ms | 4.31 ms | 4.59 ms | 5.25 ms | 4.34 ms | 67.3 KB |
| insert | ManyOwners | 100 | unnest | 2.95 ms | 3.33 ms | 3.07 ms | 3.20 ms | 3.38 ms | 3.00 ms | 3.15 ms | 3.43 ms | 3.27 ms | 4,009 B |
| insert | Tenant | 10 | batch | 849.2 μs | 850.2 μs | 869.8 μs | 884.3 μs | 902.1 μs | 841.0 μs | 949.2 μs | 983.1 μs | 877.5 μs | 9,965 B |
| insert | Tenant | 10 | control | 859.1 μs | 854.7 μs | 910.9 μs | 856.4 μs | 868.1 μs | 816.0 μs | 871.4 μs | 936.0 μs | 857.6 μs | 9,961 B |
| insert | Tenant | 10 | unnest | 688.0 μs | 693.5 μs | 706.0 μs | 715.0 μs | 732.0 μs | 709.9 μs | 690.1 μs | 778.3 μs | 708.2 μs | 2,805 B |
| insert | Tenant | 100 | batch | 4.73 ms | 4.72 ms | 4.78 ms | 5.11 ms | 5.22 ms | 4.69 ms | 5.21 ms | 5.49 ms | 4.95 ms | 87.4 KB |
| insert | Tenant | 100 | control | 4.68 ms | 4.66 ms | 4.81 ms | 4.87 ms | 4.66 ms | 5.06 ms | 4.77 ms | 4.79 ms | 4.82 ms | 87.4 KB |
| insert | Tenant | 100 | unnest | 3.19 ms | 3.88 ms | 3.34 ms | 3.30 ms | 3.57 ms | 3.37 ms | 3.24 ms | 3.82 ms | 3.35 ms | 5,681 B |
| delete | GuidKeys | 10 | batch | 571.9 μs | 559.3 μs | 544.1 μs | 538.1 μs | 581.0 μs | 541.6 μs | 552.8 μs | 562.7 μs | 557.8 μs | 8,628 B |
| delete | GuidKeys | 10 | control | 545.4 μs | 565.4 μs | 528.5 μs | 548.2 μs | 554.9 μs | 535.5 μs | 817.9 μs | 566.5 μs | 549.8 μs | 8,627 B |
| delete | GuidKeys | 10 | unnest | 335.6 μs | 341.7 μs | 345.4 μs | 335.3 μs | 348.7 μs | 330.3 μs | 325.8 μs | 328.5 μs | 339.8 μs | 3,297 B |
| delete | GuidKeys | 100 | batch | 3.43 ms | 3.38 ms | 3.27 ms | 3.31 ms | 3.56 ms | 3.31 ms | 3.48 ms | 3.52 ms | 3.42 ms | 69.2 KB |
| delete | GuidKeys | 100 | control | 3.28 ms | 3.43 ms | 3.18 ms | 3.28 ms | 3.37 ms | 3.19 ms | 3.75 ms | 3.43 ms | 3.34 ms | 69.2 KB |
| delete | GuidKeys | 100 | unnest | 1.47 ms | 1.52 ms | 1.52 ms | 1.47 ms | 1.48 ms | 1.45 ms | 1.46 ms | 1.50 ms | 1.48 ms | 6,177 B |
| delete | ManyOwners | 10 | batch | 527.2 μs | 552.6 μs | 547.1 μs | 548.7 μs | 592.7 μs | 527.5 μs | 556.7 μs | 532.2 μs | 544.5 μs | 8,465 B |
| delete | ManyOwners | 10 | control | 531.8 μs | 540.1 μs | 521.9 μs | 515.1 μs | 544.9 μs | 509.7 μs | 730.4 μs | 544.5 μs | 533.4 μs | 8,468 B |
| delete | ManyOwners | 10 | unnest | 322.2 μs | 332.5 μs | 327.5 μs | 336.1 μs | 334.9 μs | 327.2 μs | 330.9 μs | 337.5 μs | 331.6 μs | 3,140 B |
| delete | ManyOwners | 100 | batch | 3.08 ms | 3.19 ms | 3.17 ms | 3.53 ms | 3.59 ms | 3.06 ms | 3.52 ms | 3.28 ms | 3.25 ms | 67.7 KB |
| delete | ManyOwners | 100 | control | 3.07 ms | 3.13 ms | 3.05 ms | 3.08 ms | 3.33 ms | 3.29 ms | 3.60 ms | 3.35 ms | 3.22 ms | 67.7 KB |
| delete | ManyOwners | 100 | unnest | 1.36 ms | 1.41 ms | 1.40 ms | 1.34 ms | 1.37 ms | 1.35 ms | 1.37 ms | 1.40 ms | 1.37 ms | 4,585 B |
| delete | Tenant | 10 | batch | 578.6 μs | 585.8 μs | 577.6 μs | 622.6 μs | 605.6 μs | 568.9 μs | 793.5 μs | 602.2 μs | 597.3 μs | 10.1 KB |
| delete | Tenant | 10 | control | 573.3 μs | 589.8 μs | 573.9 μs | 568.4 μs | 611.3 μs | 740.7 μs | 767.5 μs | 610.2 μs | 598.3 μs | 10.1 KB |
| delete | Tenant | 10 | unnest | 362.2 μs | 366.6 μs | 368.6 μs | 360.9 μs | 360.7 μs | 361.9 μs | 357.4 μs | 372.5 μs | 364.0 μs | 3,180 B |
| delete | Tenant | 100 | batch | 3.50 ms | 3.58 ms | 3.50 ms | 3.57 ms | 3.72 ms | 4.04 ms | 3.97 ms | 4.01 ms | 3.69 ms | 87.8 KB |
| delete | Tenant | 100 | control | 3.51 ms | 3.48 ms | 3.39 ms | 3.40 ms | 4.11 ms | 3.69 ms | 3.78 ms | 3.52 ms | 3.54 ms | 87.8 KB |
| delete | Tenant | 100 | unnest | 1.63 ms | 1.61 ms | 1.57 ms | 1.57 ms | 1.58 ms | 1.56 ms | 1.60 ms | 1.63 ms | 1.59 ms | 6,063 B |
| delete, large table | LongKeys | 100 | batch | 3.20 ms | 3.29 ms | 3.18 ms | 3.13 ms | 3.36 ms | 3.09 ms | 3.20 ms | 3.44 ms | 3.20 ms | 67.7 KB |
| delete, large table | LongKeys | 100 | control | 3.27 ms | 3.34 ms | 3.07 ms | 3.07 ms | 3.12 ms | 3.00 ms | 3.20 ms | 3.65 ms | 3.18 ms | 67.7 KB |
| delete, large table | LongKeys | 100 | unnest | 576.2 μs | 614.4 μs | 601.1 μs | 558.9 μs | 569.7 μs | 564.5 μs | 563.1 μs | 741.0 μs | 576.9 μs | 4,569 B |
| delete, large table | LongKeys | 100 | unnest, count | 549.8 μs | 576.6 μs | 587.1 μs | 550.6 μs | 567.5 μs | 533.2 μs | 549.2 μs | 621.9 μs | 560.3 μs | 4,383 B |
| delete, large table | LongKeys | 1,000 | batch | 27.73 ms | 29.04 ms | 29.25 ms | 28.26 ms | 32.39 ms | 27.83 ms | 30.04 ms | 29.82 ms | 29.16 ms | 654.7 KB |
| delete, large table | LongKeys | 1,000 | control | 28.33 ms | 29.62 ms | 28.26 ms | 28.53 ms | 28.72 ms | 27.88 ms | 30.06 ms | 29.91 ms | 28.80 ms | 654.8 KB |
| delete, large table | LongKeys | 1,000 | unnest | 2.71 ms | 2.74 ms | 2.81 ms | 2.70 ms | 2.77 ms | 2.68 ms | 2.71 ms | 2.82 ms | 2.73 ms | 18.6 KB |
| delete, large table | LongKeys | 1,000 | unnest, count | 2.76 ms | 2.94 ms | 2.86 ms | 2.72 ms | 2.87 ms | 2.71 ms | 2.71 ms | 2.89 ms | 2.83 ms | 18.4 KB |

## Through the flush, as built

The sections above measured the two statements by hand. This one measures a Torpor flush, `main`
against the branch that built Slice 5 of ADR-0035, and is what set the two thresholds.

### Verdict

- **Inserts: one statement from 10 links.** Faster with all four key shapes at every size measured
  (10, 20, 50, 100).
- **Deletes: one statement from 7 links.** At 5 rows it was 12% to 17% slower than a command per
  link, and at 6 still 5% slower with a composite key. At 7 none of `long`, `guid` and
  `tenant`, the shapes run there, is slower; at 8 all four are faster.
- **A supplied connection** not yet asked about arrays groups only from 50 links.
- **Below the thresholds no row measured is slower** at 1, 2 or 5 rows by the rule under "Method"
  below, and a flush allocates less than on `main`. The rounds disagree on the sign in those rows,
  and the `long` delete of 5 rows reads +0.9% against a control of +0.0%. A flat update with a
  generated version allocates the same.

### Method

- A console harness with its own mappings, built unchanged against each tree, times
  `FlushAsync` alone. Sessions are loaded and changed before the clock starts, and the join table is
  restored and analyzed before each iteration. 32 flushes an iteration (8 at 100 rows, 2 at 1,000),
  12 warm-up iterations and 40 measured (30 at 1,000). A time is the median iteration over its
  flushes; bytes are `GC.GetTotalAllocatedBytes`.
- Each round runs the processes in the order main, branch, branch, main. 6 rounds. "Difference" is
  the median over rounds of branch over main, "Control" the second `main` run over the first. A row
  is *faster* or *slower* only when every round agrees on the sign and the median exceeds the
  control.
- PostgreSQL 18 in Docker on a 4 vCPU cloud VM, `fsync=off`, pinned to one CPU; the client pinned to
  two others and connected to the container's address. .NET 10.
- The tables with several key shapes come from a console harness that is not in the repository; it
  was written before the benchmarks of this note were on `main`.
- Shapes: `long` keys and one owner; `uuid` keys; `many` owners with two links each; composite keys
  that share a tenant column (`tenant` in the tables).

### The flush as built, with this note's benchmarks

The required comparison, after `main` was merged in: `JoinInsertBenchmarks.Torpor` and
`JoinDeleteBenchmarks.Torpor`, `main` at `2793c01` against the branch at `333b9ec`, 6 rounds in ABBA
order with the second `main` run as the control, nothing else running. Both sides were built with 6
warm-up and 20 measured iterations instead of 10 and 40, to fit the time available. PostgreSQL 17 as
under the first "Method" section, that of the measurement by hand (`fsync` on), on one CPU, the client on two others. **No regression at 1, 2 or 5
rows**, in time or in bytes.

| Operation | Rows | main P50 (us) | branch P50 (us) | Difference | Per round | Control | Control per round | main B | branch B | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| delete | 1 | 193.5 | 190.0 | -1.5% | -16.9% to +8.5% | -1.9% | -30.7% to +3.2% | 2,792 | 2,763 | not distinguishable |
| delete | 2 | 291.6 | 285.1 | -0.6% | -15.4% to +2.8% | -1.7% | -33.5% to +6.0% | 4,868 | 4,844 | not distinguishable |
| delete | 5 | 392.2 | 392.4 | +0.1% | -2.5% to +11.3% | +0.6% | -22.1% to +3.9% | 7,390 | 7,364 | not distinguishable |
| delete | 10 | 547.7 | 378.5 | -30.8% | -34.1% to -22.4% | -0.6% | -19.2% to +3.7% | 11,756 | 6,062 | faster |
| delete | 100 | 3,067.2 | 1,398.8 | -53.8% | -54.6% to -51.0% | +0.4% | -7.6% to +2.4% | 87,182 | 21,752 | faster |
| delete | 1,000 | 27,608.3 | 5,611.9 | -79.6% | -80.1% to -78.7% | +0.1% | -1.8% to +3.7% | 808,782 | 152,984 | faster |
| insert | 1 | 296.8 | 296.6 | -1.2% | -8.7% to +2.2% | +3.8% | -5.1% to +54.7% | 2,742 | 2,728 | not distinguishable |
| insert | 2 | 359.4 | 359.6 | -1.1% | -7.9% to +3.2% | +2.9% | -6.6% to +52.0% | 3,934 | 3,910 | not distinguishable |
| insert | 5 | 537.7 | 535.1 | +0.4% | -3.2% to +1.6% | +2.6% | -4.1% to +29.7% | 6,768 | 6,739 | not distinguishable |
| insert | 10 | 813.2 | 712.8 | -12.5% | -16.9% to -10.0% | +0.2% | -8.5% to +16.8% | 11,830 | 6,366 | faster |
| insert | 100 | 4,581.9 | 3,053.9 | -33.9% | -34.3% to -31.0% | -1.5% | -5.9% to +3.6% | 98,571 | 33,376 | faster |
| insert | 1,000 | 41,750.0 | 26,538.6 | -36.0% | -36.8% to -34.9% | +0.3% | -3.5% to +2.5% | 931,816 | 276,275 | faster |

The gain at 100 and 1,000 rows is smaller than in the console harness below: here `fsync` is on, and
each flush pays its commit either way.

### The flush as built

The branch at `257ebba`, after review. In one round of `long` deletes of 2 rows a `main` run was an
outlier, which widens that row's ranges; its verdict is that of the other five.

| Shape | Op | Rows | main P50 (us) | branch P50 (us) | Difference | Per round | Control | Control per round | main B | branch B | Verdict |
|---|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| guid | delete | 8 | 392.4 | 350.8 | -10.5% | -14.3% to -9.4% | +0.6% | -1.9% to +3.5% | 9,816 | 5,264 | faster |
| long | delete | 1 | 139.2 | 140.7 | +0.7% | -7.2% to +2.5% | +1.1% | -2.6% to +5.8% | 2,816 | 2,792 | not distinguishable |
| long | delete | 2 | 215.8 | 216.1 | +0.7% | -62.8% to +2.3% | +0.9% | -75.1% to +6.7% | 4,896 | 4,872 | not distinguishable |
| long | delete | 5 | 297.9 | 299.9 | +0.9% | -4.4% to +1.6% | +0.0% | -2.5% to +4.6% | 7,416 | 7,392 | not distinguishable |
| long | delete | 10 | 448.7 | 350.7 | -21.9% | -26.3% to -20.5% | +0.8% | -1.8% to +3.0% | 11,784 | 6,088 | faster |
| long | delete | 100 | 3,104.1 | 513.4 | -83.4% | -84.7% to -83.1% | -0.4% | -11.7% to +5.4% | 87,208 | 21,776 | faster |
| long | delete | 1000 | 28,372.0 | 1,864.2 | -93.5% | -93.7% to -93.4% | -1.0% | -3.3% to +4.6% | 808,816 | 153,088 | faster |
| many | delete | 8 | 396.2 | 352.7 | -10.9% | -15.5% to -10.4% | +0.4% | -1.4% to +2.6% | 10,688 | 6,264 | faster |
| tenant | delete | 8 | 422.5 | 388.3 | -8.0% | -14.3% to -7.8% | +0.4% | -1.7% to +3.8% | 12,064 | 6,472 | faster |
| guid | insert | 10 | 274.4 | 207.2 | -24.6% | -28.2% to -21.2% | +3.2% | -3.9% to +8.4% | 12,920 | 7,296 | faster |
| long | insert | 1 | 153.4 | 153.1 | -0.3% | -2.2% to +2.0% | +3.6% | -7.0% to +6.8% | 3,344 | 3,320 | not distinguishable |
| long | insert | 2 | 145.9 | 146.5 | +0.3% | -3.7% to +2.5% | -1.8% | -4.3% to +4.7% | 4,200 | 4,176 | not distinguishable |
| long | insert | 5 | 188.5 | 188.1 | -0.2% | -4.2% to +0.4% | -1.2% | -2.2% to +4.0% | 7,024 | 7,000 | not distinguishable |
| long | insert | 10 | 261.0 | 197.1 | -25.1% | -27.1% to -20.5% | +2.5% | -5.5% to +6.6% | 12,096 | 6,632 | faster |
| long | insert | 100 | 1,328.8 | 437.4 | -66.9% | -69.1% to -64.5% | +1.8% | -2.6% to +3.4% | 98,832 | 33,632 | faster |
| long | insert | 1000 | 11,198.7 | 2,367.6 | -78.9% | -80.7% to -77.9% | +0.7% | -1.1% to +2.8% | 932,072 | 276,480 | faster |
| many | insert | 10 | 265.1 | 200.6 | -24.4% | -28.2% to -21.5% | +3.7% | -3.9% to +6.9% | 13,424 | 7,960 | faster |
| tenant | insert | 10 | 285.1 | 214.7 | -24.7% | -28.6% to -20.0% | +1.5% | -2.9% to +5.7% | 15,296 | 8,264 | faster |
| flat | update | 1 | 171.8 | 171.7 | -0.1% | -10.7% to +4.5% | +0.4% | -19.2% to +18.5% | 1,968 | 1,968 | not distinguishable |
| flat | update | 5 | 403.1 | 405.3 | +0.3% | -1.0% to +0.5% | +0.8% | -3.7% to +3.9% | 6,920 | 6,920 | not distinguishable |

### Connections the application supplies

Every flush on a new `NpgsqlConnection` and its transaction, as an application with one of each for
a unit of work does. Such a connection is asked about arrays only from 50 links
(`JoinArrayThresholds.WorthAsking`), and each one is asked again.

| Shape | Op | Rows | main P50 (us) | branch P50 (us) | Difference | Per round | Control | Control per round | main B | branch B | Verdict |
|---|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| long | delete | 8 | 473.3 | 476.4 | +0.7% | -4.3% to +2.0% | +2.5% | -4.4% to +5.2% | 9,448 | 9,424 | not distinguishable |
| long | delete | 50 | 1,625.1 | 556.5 | -65.7% | -67.3% to -64.7% | +1.4% | -2.9% to +6.5% | 44,856 | 20,720 | faster |
| long | delete | 100 | 3,086.9 | 543.7 | -82.5% | -83.1% to -81.4% | +1.4% | -5.5% to +9.2% | 86,736 | 29,240 | faster |
| long | insert | 10 | 268.0 | 271.4 | +1.6% | -3.1% to +7.8% | +4.4% | -4.6% to +7.1% | 12,552 | 12,528 | not distinguishable |
| long | insert | 50 | 783.7 | 401.5 | -48.8% | -55.3% to -44.1% | +3.1% | -4.4% to +7.7% | 50,384 | 25,816 | faster |

An earlier build asked at every size. Its cold reviewer measured 8 deletes at 544 to 571 us on a new
connection each time, against 454 to 492 us with grouping off.

### Insert threshold

Measured with a build that groups inserts from 2 links, so that every size below is one statement.

| Shape | Op | Rows | main P50 (us) | grouped P50 (us) | Difference | Per round | Control | Control per round | main B | grouped B | Verdict |
|---|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| guid | insert | 10 | 263.3 | 202.3 | -23.4% | -28.6% to -20.3% | +0.2% | -7.0% to +6.3% | 12,920 | 7,384 | faster |
| guid | insert | 20 | 401.9 | 250.8 | -36.8% | -45.1% to -26.8% | -3.0% | -19.7% to +5.5% | 24,016 | 11,952 | faster |
| guid | insert | 50 | 777.9 | 359.0 | -53.1% | -57.9% to -48.1% | +2.3% | -7.1% to +9.6% | 54,176 | 21,816 | faster |
| guid | insert | 100 | 1,353.1 | 489.1 | -63.8% | -65.9% to -62.4% | -1.0% | -5.0% to +3.1% | 108,056 | 42,416 | faster |
| long | insert | 10 | 288.8 | 238.0 | -17.2% | -23.9% to -8.7% | -1.8% | -13.3% to +21.6% | 12,144 | 6,770 | faster |
| long | insert | 20 | 362.6 | 198.0 | -45.3% | -47.7% to -39.4% | +0.2% | -5.6% to +5.8% | 22,184 | 10,440 | faster |
| long | insert | 50 | 785.5 | 322.3 | -57.7% | -63.2% to -52.4% | -1.9% | -10.9% to +8.0% | 49,928 | 18,368 | faster |
| long | insert | 100 | 1,322.8 | 440.2 | -66.9% | -67.9% to -63.9% | -1.6% | -5.0% to +7.1% | 98,832 | 34,792 | faster |
| many | insert | 10 | 253.2 | 197.1 | -22.4% | -23.6% to -16.4% | +0.5% | -7.0% to +5.1% | 13,424 | 8,048 | faster |
| many | insert | 20 | 373.9 | 207.8 | -44.3% | -45.1% to -40.1% | -0.4% | -4.3% to +3.6% | 25,304 | 13,560 | faster |
| many | insert | 50 | 768.2 | 335.4 | -55.7% | -61.6% to -52.4% | +1.6% | -9.0% to +7.1% | 59,080 | 27,520 | faster |
| many | insert | 100 | 1,349.5 | 464.4 | -65.4% | -68.0% to -63.3% | -1.2% | -4.2% to +4.7% | 116,656 | 52,616 | faster |
| tenant | insert | 10 | 271.1 | 225.6 | -16.5% | -22.2% to -9.2% | -1.6% | -5.8% to +0.8% | 15,296 | 8,352 | faster |
| tenant | insert | 20 | 392.8 | 235.8 | -40.0% | -42.4% to -34.4% | +0.8% | -6.2% to +2.9% | 28,584 | 13,272 | faster |
| tenant | insert | 50 | 827.2 | 368.6 | -55.9% | -59.6% to -49.6% | +4.3% | -8.3% to +8.3% | 65,928 | 24,800 | faster |
| tenant | insert | 100 | 1,444.5 | 483.3 | -66.6% | -68.3% to -64.3% | -0.1% | -4.5% to +4.2% | 130,832 | 47,224 | faster |

### Delete threshold

At 5 and 6 rows, with a build that grouped deletes from 5:

| Shape | Op | Rows | main P50 (us) | branch P50 (us) | Difference | Per round | Control | Control per round | main B | branch B | Verdict |
|---|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| guid | delete | 5 | 286.5 | 333.4 | +14.5% | +8.2% to +23.7% | +1.2% | -7.0% to +12.2% | 7,608 | 5,160 | slower |
| long | delete | 5 | 291.1 | 325.2 | +11.7% | +7.4% to +13.8% | +1.9% | -1.7% to +6.8% | 7,416 | 5,048 | slower |
| many | delete | 6 | 326.7 | 332.8 | +3.6% | -1.9% to +6.2% | -2.3% | -7.7% to +8.2% | 8,800 | 5,680 | not distinguishable |
| tenant | delete | 5 | 303.5 | 369.0 | +17.0% | +13.7% to +22.7% | -0.7% | -8.6% to +14.2% | 8,976 | 6,040 | slower |

At 6, 7 and 8 rows, on the same build:

| Shape | Op | Rows | main P50 (us) | branch P50 (us) | Difference | Per round | Control | Control per round | main B | branch B | Verdict |
|---|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| guid | delete | 6 | 327.5 | 336.3 | +2.1% | -0.9% to +5.4% | +0.5% | -1.6% to +6.8% | 8,381 | 5,176 | not distinguishable |
| guid | delete | 7 | 353.1 | 333.9 | -5.7% | -7.9% to -1.6% | +0.7% | -6.2% to +9.1% | 9,040 | 5,144 | faster |
| guid | delete | 8 | 382.5 | 338.0 | -12.0% | -15.2% to -10.6% | +0.6% | -3.2% to +4.6% | 9,816 | 5,264 | faster |
| long | delete | 6 | 393.1 | 392.6 | +1.3% | -2.6% to +4.5% | -1.6% | -4.0% to +9.9% | 8,600 | 5,527 | not distinguishable |
| long | delete | 7 | 348.3 | 329.9 | -5.5% | -7.8% to -2.2% | +0.8% | -2.1% to +6.7% | 8,776 | 4,992 | faster |
| long | delete | 8 | 377.2 | 329.2 | -12.2% | -15.5% to -9.9% | +1.2% | -2.0% to +5.3% | 9,504 | 5,080 | faster |
| tenant | delete | 6 | 346.9 | 366.9 | +4.9% | +4.5% to +8.7% | +0.1% | -6.1% to +6.4% | 10,048 | 6,128 | slower |
| tenant | delete | 7 | 382.7 | 371.3 | -2.9% | -7.1% to +2.2% | +0.6% | -6.0% to +7.0% | 11,016 | 6,264 | not distinguishable |
| tenant | delete | 8 | 413.8 | 378.2 | -9.3% | -12.5% to -6.7% | +0.8% | -4.4% to +3.2% | 12,064 | 6,472 | faster |

### 100,000 links

Measured on the build before review. One flush, one owner, `long` keys, 3 iterations, one run each (not an ABBA comparison).

| Operation | main | branch | main allocated | branch allocated |
|---|---:|---:|---:|---:|
| insert | 1.19 s | 208 ms | 94 MB | 29 MB |
| delete | 2.89 s | 153 ms | 91 MB | 18 MB |
