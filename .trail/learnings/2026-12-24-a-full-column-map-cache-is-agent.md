---
title: "A full column map cache is left as it is: resolving a header again costs too little to show end to end"
author: Agent
date: 2026-12-24
branch: perf/column-map-cache
cost: { minutes: 34, tokens: 263141 }
id: l-2da9f415
scope: repo
status: active
src: agent
touches:
  - docs/benchmarks/0026-full-column-map-cache.md
  - benchmarks/Torpor.Benchmarks/Queries/ColumnMaps/ColumnMapCacheBenchmarks.cs
  - benchmarks/Torpor.Benchmarks/Program.cs
  - benchmarks/Torpor.Benchmarks/Queries/ColumnMaps/CacheFill.cs
  - benchmarks/Torpor.Benchmarks/Queries/ColumnMaps/CacheState.cs
  - benchmarks/Torpor.Benchmarks/Queries/ColumnMaps/CommandTexts.cs
  - benchmarks/Torpor.Benchmarks/Queries/ColumnMaps/FactoryInternals.cs
  - benchmarks/Torpor.Benchmarks/Queries/ColumnMaps/FilterSequence.cs
  - benchmarks/Torpor.Benchmarks/Queries/ColumnMaps/MeasuredDatabase.cs
  - benchmarks/Torpor.Benchmarks/Queries/ColumnMaps/MeasuredRows.cs
---

## Decided
The column map cache keeps its bound of 64 texts and never evicts (ADR-0042, slice 2). The cost rule (one-row query: 2% slower or 10% more bytes) did not trip.

## Tried and ruled out
Judging the cost by end-to-end timing alone: on a 4 vCPU cloud VM two builds of the same code differ by far more than 2% in many rounds. The isolated cost of resolving a header is what bounds the share.

## Watch out
End-to-end database timings on such a VM were steadier with PostgreSQL pinned to one CPU, the client pinned to two others, and the client connected to the container address instead of the published port (which goes through docker-proxy).

In the code:
docs/benchmarks/0026-full-column-map-cache.md; harness in benchmarks/Torpor.Benchmarks/Queries/ColumnMaps (`column-map-cache <shape> <rows> <hit|full|mix> <off|on>`).
