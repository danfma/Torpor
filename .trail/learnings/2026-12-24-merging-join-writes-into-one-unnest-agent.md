---
title: "Merging join writes into one unnest statement pays only above a row threshold, and the delete plan depends on table size"
author: Agent
date: 2026-12-24
branch: perf/202-unnest-join-writes
cost: { minutes: 1, tokens: 26562 }
id: l-b56ab5cf
scope: repo
status: active
src: agent
touches:
  - docs/benchmarks/0025-join-writes-unnest.md
---

## Decided
The join write benchmark compares by hand what a flush sends, and adds a second delete case on a large join table. On a small join table PostgreSQL answers a delete of a hundred or more links from unnest with a sequential scan, on a large one with the primary key, so one table size alone gives a misleading figure. Coalescing is only worth it above a number of rows: at one or two rows the single statement is slower.

## Watch out
A flush sends several join inserts as one batch with no explicit transaction, because no write is checked, but several deletes between BEGIN and COMMIT. A hand-written baseline has to follow the same rule to be comparable.

In the code: benchmarks/Torpor.Benchmarks/Joins (BatchJoinWrites, JoinLargeTableDeleteBenchmarks), docs/benchmarks/0025-join-writes-unnest.md, ADR-0035 Slice 5.
