---
title: "A benchmark's Dry or short-run allocations for one database read swing by hundreds of bytes and do not show a real extra allocation"
author: Agent
date: 2026-12-23
branch: bench/93-tph-benchmarks
cost: { minutes: 25, tokens: 66863 }
id: l-51f31087
scope: repo
status: active
replaces: l-0fd90191
src: agent
touches:
  - benchmarks/Torpor.Benchmarks/Hierarchy/HierarchyGetBenchmarks.cs
---

## Decided
Do not chase an allocation gap between two async single-row reads until a warm, repeated run or a synchronous measurement shows it. A 1 kB gap between a hierarchy root read and a flat read in a Dry run was not real: synchronous reads allocated the same for both.

Adding mappings to the benchmark project raises the allocations of its other benchmarks: every mapping of an assembly lands in one generated registry, and each per-session array has a slot per entity type. A session and a write-only stateless session allocate one such array, a reading stateless session two.

Benchmarks that update rows turn autovacuum off on their tables and vacuum after each iteration.

## Tried and ruled out
A Dry run measures the first call. A short job still moved by about 0.3 kB, and the flat read's own async total varied by about 0.4 kB between rounds, with how often the socket read suspends.

Relying on heap-only updates instead of vacuuming: a medium job showed no autovacuum and a stable size, but the longer default job showed autovacuum running and the two tables growing unequally.

## Watch out
The generator has no way to leave one mapping out of the registry.

In the code: HierarchyGetBenchmarks, HierarchyDirtyFlushBenchmarks, PaymentStorage, EntityTrackers constructor, StatelessSession, TorporMappings.AddTo.
