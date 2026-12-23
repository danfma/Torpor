---
title: "A criteria holds nothing it can ask the session for, because every field costs each entity query bytes"
author: Daniel
date: 2026-12-23
branch: feat/99-projections-criteria
cost: { minutes: 30, tokens: 89577 }
id: l-740c1361
scope: repo
status: active
src: agent
touches:
  - src/Torpor.Generators/Contexts/Queries/Translation/SelectionBinder.cs
  - tests/Torpor.Allocations.Tests/ProjectionAllocationTests.cs
  - docs/adr/0041-projections-in-criteria.md
  - docs/guide/diagnostics-reference.md
  - src/Torpor/Contexts/QueryAttribute.cs
  - src/Torpor/Sessions/Queries/Criteria/PagedSelectShape.cs
  - src/Torpor/Sessions/Queries/Criteria/Projection.cs
  - src/Torpor/Sessions/Queries/IProjection.cs
  - src/Torpor/Sessions/Queries/IQueryOrigin.cs
  - src/Torpor/Sessions/Queries/ResultTransformer.cs
---

## Decided
A projected criteria asks its origin session for the value conversions instead of the command structs carrying a reference to them. A column's projection and its OrNull are made once and kept.

## Tried and ruled out
Removing only the doubled entity shape from the entity select got back half of the growth. The other half was the conversions reference that every criteria, projected or not, had started to hold. The behaviour tests and the pinned projected-query bytes did not show it: only measuring an entity query against the main branch did.

## Watch out
A new dependency that only projections need must not become a field of the criteria or of its command structs. Measure an entity criteria query, stateless and tracked, against the base before and after.

In the code: IQueryOrigin.Conversions; CriteriaCommands and StatelessCriteriaCommands.
