# Benchmark 0022: element collections against `jsonb` lists (#95)

[ADR-0036](../adr/0036-element-collections.md) stores a collection of values in a child table and
replaces it whole when it changes. This note measures what an unchanged bag adds to a flush, and
what reading and changing one costs against the same list in a `jsonb` column
([ADR-0027](../adr/0027-jsonb-columns.md)).

Written on 2026-12-22. **Development notes, not a public claim.**

**Read this first.**

- With 100 loaded owners, an unchanged bag adds **0 B** and about **13 ns** per owner to a flush,
  whether or not it was read. A `jsonb` list of 10 values adds about **818 ns**, because the flush
  serializes it to compare it. With a single owner the bag adds about 47 ns, so part of its cost is
  fixed per flush.
- Reading an invoice with its bag took about **96 μs** more than with its document (1.5× at 10
  values, 1.4× at 50): it is a second statement.
- Changing one value is where the bag loses: load, edit and flush took **2.9×** as long as the
  document at 10 values and **5.2×** at 50. The write alone was an estimated 3.9× and 7.3×.
- A bag read allocated less than a document read: 6.82 KB against 7.89 KB at 10 values, 11.77 KB
  against 24.85 KB at 50. A bag edit allocated about twice as much as a document edit.

## Machine and method

| Item | Value |
|---|---|
| Machine | Cloud sandbox `torpor-bench-20261222-191310-63651-2480`, `large` (8 vCPU, 16 GiB), AMD EPYC 2.65GHz, Debian GNU/Linux 13 (trixie) |
| PostgreSQL | `postgres:17-alpine`, Docker limits 2 CPUs / 2 GiB, on the same machine as the benchmark |
| .NET | SDK 11.0.100, runtime 10.0.16 (X64 RyuJIT x86-64-v3); BenchmarkDotNet 0.15.8 `MemoryDiagnoser`, 3 launches |
| Commit | `74da5539` (`feat/95-element-collections-docs-bench`) |
| Dataset | 100 invoices of each kind, all versioned (`int`), with the same allocations (`readonly record struct` of a string, an `int` and a nullable string); the child table has a foreign key and an index on it |

Command:

```bash
scripts/run-benchmarks-cloud.sh --size large -- --filter '*Collections.Elements*' --launchCount 3
```

It was run once. The code is in `benchmarks/Torpor.Benchmarks/Collections/Elements/`.

## Clean flush

A session holds N loaded, unchanged invoices with 10 allocations each, and flushes. No command is
sent.

| Benchmark | Owners | Mean | StdDev | P50 | P95 | Allocated |
|---|---:|---:|---:|---:|---:|---:|
| WithoutCollection | 1 | 47.70 ns | 2.505 ns | 49.03 ns | 49.97 ns | 0 B |
| WithUnreadBag | 1 | 95.67 ns | 0.469 ns | 95.58 ns | 96.41 ns | 0 B |
| WithReadBag | 1 | 96.20 ns | 0.320 ns | 96.17 ns | 96.70 ns | 0 B |
| WithDocument | 1 | 849.4 ns | 13.99 ns | 843.0 ns | 870.2 ns | 0 B |
| WithoutCollection | 100 | 476.5 ns | 6.156 ns | 473.1 ns | 485.5 ns | 0 B |
| WithUnreadBag | 100 | 1,729.7 ns | 2.424 ns | 1,729.6 ns | 1,733.3 ns | 0 B |
| WithReadBag | 100 | 1,763.3 ns | 22.88 ns | 1,770.2 ns | 1,792.1 ns | 0 B |
| WithDocument | 100 | 82,030 ns | 2,367 ns | 82,279 ns | 85,181 ns | 0 B |

The per-owner figures above are the P50 difference from `WithoutCollection` at 100 owners, divided
by 100. For an initialized bag, the 0 B is also pinned by
`tests/Torpor.Allocations.Tests/ElementCollectionAllocationTests.cs`.

## Reading and changing one invoice

Every operation opens a session. An edit loads the invoice with its values, changes one, and
flushes.

| Benchmark | Values | Mean | StdDev | P50 | P95 | Allocated |
|---|---:|---:|---:|---:|---:|---:|
| ReadBag | 10 | 288.4 μs | 8.32 μs | 287.3 μs | 300.1 μs | 6.82 KB |
| ReadDocument | 10 | 192.0 μs | 12.36 μs | 191.1 μs | 210.6 μs | 7.89 KB |
| EditBag | 10 | 1,371.6 μs | 70.92 μs | 1,355.2 μs | 1,494.7 μs | 21.20 KB |
| EditDocument | 10 | 463.9 μs | 29.83 μs | 462.4 μs | 514.6 μs | 10.72 KB |
| ReadBag | 50 | 312.7 μs | 13.72 μs | 314.7 μs | 332.8 μs | 11.77 KB |
| ReadDocument | 50 | 218.0 μs | 7.82 μs | 218.8 μs | 228.8 μs | 24.85 KB |
| EditBag | 50 | 3,163.9 μs | 280.89 μs | 3,052.1 μs | 3,784.3 μs | 69.93 KB |
| EditDocument | 50 | 596.0 μs | 19.98 μs | 592.4 μs | 630.8 μs | 34.54 KB |

The write alone was not measured. This estimates it as the P50 of the edit minus the P50 of the
read. A difference of medians is not the median of the difference, and the read ran on freshly
vacuumed tables while the edit also reads past the dead rows of earlier edits:

| Values | Bag | Document | Ratio |
|---:|---:|---:|---:|
| 10 | 1,067.9 μs | 271.3 μs | 3.9× |
| 50 | 2,737.4 μs | 373.6 μs | 7.3× |

Between those two sizes, that is roughly 42 μs more per extra value in the bag.

## Limits

- PostgreSQL runs on the same machine, so a round trip costs almost nothing. The bag's edit makes
  more of them (the owner's version guard is sent and verified before the rows), so over a network
  its absolute cost grows more than the document's.
- The invoices are versioned. An unversioned owner, or a bag mapped with `.OptimisticLock(false)`,
  sends no guard; that was not measured.
- Every edit leaves dead rows. The edits cycle over 100 invoices to spread them, but the bag at 50
  values still had the widest spread (StdDev 9% of the mean).
- BenchmarkDotNet reported `MultimodalDistribution` on `WithoutCollection` (`mValue = 3.03`),
  `ReadBag` (2.84), `ReadDocument` (3.03) and `EditDocument` (2.83), and removed 9 outliers of
  `EditBag` (3.77 to 3.89 ms). With one run, read the ratios as approximate.
- The setup checks and the names of the benchmark code changed after `74da5539`, from review; the
  measured operations did not, so the run was not repeated.
- Only JIT was measured. The `npgsql-aot` CI job checks that element collections work under Native
  AOT; it does not run these benchmarks.

## What it means for the ADR

The numbers support the guidance of ADR-0036: a bag fits values that are read and queried far more
often than they change. They do not by themselves justify a keyed diff or a multi-row insert, which
stay out of scope until an application needs them.
