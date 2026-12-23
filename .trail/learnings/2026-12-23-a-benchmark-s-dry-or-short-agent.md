---
title: "A benchmark's Dry or short-run allocations for one database read swing by hundreds of bytes and do not show a real extra allocation"
author: Agent
date: 2026-12-23
branch: bench/93-tph-benchmarks
cost: { minutes: 15, tokens: 3721 }
id: l-0fd90191
scope: repo
status: active
src: agent
---

## Decided
Do not chase an allocation gap between two async single-row reads until a warm, repeated run or a synchronous measurement shows it. A 1 kB gap between a hierarchy root read and a flat read in a Dry run was not real: synchronous reads allocated the same for both.

Separately, every mapping of an assembly lands in one generated registry and each session allocates a slot per entity type, so adding mappings to the benchmark project raises the allocations of other benchmarks in it by a reference per new type.

## Tried and ruled out
A Dry run measures the first call. A short job still moved by about 0.3 kB, and the asynchronous totals of the flat read itself varied by about 0.4 kB between rounds, with how often the socket read suspends.

## Watch out
The generator has no way to leave one mapping out of the registry.

In the code: HierarchyGetBenchmarks, EntityTrackers constructor, TorporMappings.AddTo, CompiledCatalog.SlotCount.
