---
title: "The entity select builds its columns in its own loop, because sharing the projection helper costs bytes on every query"
author: Daniel
date: 2026-12-23
branch: feat/99-projections-criteria
cost: { minutes: 143, tokens: 997524 }
id: l-699a4771
scope: repo
status: active
src: agent
touches:
  - src/Torpor/Sessions/Queries/Criteria/SelectShape.cs
  - Torpor.slnx
  - benchmarks/Torpor.Benchmarks/Sessions/NoLoaderSession.cs
  - docs/adr/0034-table-per-hierarchy-inheritance.md
  - docs/adr/0035-many-to-many-collections.md
  - docs/guide/mapping.md
  - src/Torpor.Generators/Mapping/Emission/ManyToManyMemberWriter.cs
  - src/Torpor/Mapping/ClassMapping.cs
  - src/Torpor/Sessions/Associations/ChildSelection.cs
  - src/Torpor/Sessions/Associations/CollectionEdges.cs
---

## Decided
The entity select keeps its own loop over the shape's columns, although a helper for projected columns does the same work.

## Tried and ruled out
Calling the helper with every ordinal. A review asked for it to remove the duplicate loop, but the helper takes an ordinal array, and building one per select added 72 to 104 B to every entity query and moved eight allocation pins.

## Watch out
The build and the behaviour tests stay green with the shared helper. Only the allocation suite shows the cost, so run it after touching how a select is built.

In the code:
- `src/Torpor/Sessions/Queries/Criteria/SelectShape.cs`, `ShapeColumns.cs`
- `dotnet test --project tests/Torpor.Allocations.Tests -c Release`
