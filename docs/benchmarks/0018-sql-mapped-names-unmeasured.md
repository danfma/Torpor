# Benchmark 0018: the mapped-name hole of a native query (ADR-0023, slice 2, Decision 7)

Written on 2026-12-10. **Not measured.** The slice names one benchmark, and the supervisor runs it in
the cloud sandbox (`scripts/run-benchmarks-cloud.sh`): no number is claimed here.

## What is compared

ADR-0023 Decision 7 says the hole "copies characters and allocates nothing" and that the query's text is
"still assembled on every call"; slice 2 measures it. `SqlEntityQueryBenchmarks` reads one order into a
fresh session three ways, with `AddEntity<Order>().UniqueResultAsync()`:

| Method | What it is |
|---|---|
| `Literal` (baseline) | the statement written with literal quoted names: the control |
| `Mapped` | the same statement written by hand with the holes of the generated columns (`OrderColumns.All("o")`, `OrderColumns.Table`, `OrderColumns.Id.Of("o")`) |
| `Generated` | the sample's `OrderRepository.FindNative`, a `[Sql]` method the generator implements with the same holes |

The three send the same statement text, so the PostgreSQL work is the same; they differ in how the text
is assembled (a copy of literals, against a copy of names the factory rendered once, written through
the handler's `AppendFormatted(MappedName)`).

## To run

```
scripts/run-benchmarks-cloud.sh --filter '*SqlEntityQueryBenchmarks*'
```

(or locally, for a first look: `scripts/run-benchmarks.sh --filter '*SqlEntityQueryBenchmarks*'`). Read allocated
bytes first: the claim to check is that `Mapped` and `Generated` allocate what `Literal` does, plus nothing
for the names. Time is dominated by the round trip, so it will not tell them apart.

## Expectation (a hypothesis, to be confirmed or refuted by the run)

Each `MappedName` hole is a switch and one or two string copies into the handler's pooled buffer, with the
alias written before each column of `All("o")`; the strings come from `RenderedEntityNames`, which renders
once per factory. Allocation should equal the control's. If it does not, the follow-up Decision 7 names is a
template rendered once per factory.
