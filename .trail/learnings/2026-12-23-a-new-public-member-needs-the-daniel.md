---
title: "A new public member needs the owner's decision, even one that only exists to fail with a clear message"
author: Daniel
date: 2026-12-23
branch: feat/99-projections-criteria
cost: { minutes: 98, tokens: 516171 }
id: l-0698a4fa
scope: repo
status: active
src: agent
touches:
  - src/Torpor.Generators/Contexts/Queries/Text/SelectionReader.cs
  - tests/Torpor.Generators.Tests/Contexts/TextQuerySelectionTests.cs
  - tests/Torpor.Tests/Sessions/Queries/PublicQueryContractTests.cs
  - docs/specification.md
  - src/Torpor.Generators/Contexts/Queries/CriteriaResult.cs
  - src/Torpor.Generators/Contexts/Queries/Translation/ConstructionTargets.cs
  - src/Torpor.Generators/Contexts/Queries/Translation/ProjectedSelect.cs
  - docs/adr/0041-projections-in-criteria.md
  - src/Torpor.Generators/Contexts/Queries/FetchRules.cs
  - src/Torpor.Generators/Contexts/Queries/PageRules.cs
---

## Decided
The criteria projection list takes columns, not functions. Passing a function there fails with the compiler's own CS0411. The guide and ADR-0041 say so and give the way out: project the column and apply the function to the result, or use [Sql].

## Tried and ruled out
An [Obsolete(error)] overload of Projections.Property that takes a computed value, to replace CS0411 with a message that names the way out. Ruled out for this change: no ADR foresees the member, and public API needs the owner's decision even when it can only produce an error. An analyzer for it was ruled out too. The overload stays an open proposal.

## Watch out
In the code: tests/Torpor.Generators.Tests/Contexts/TextQuerySelectionTests.cs pins CS0411; docs/guide/queries.md and docs/adr/0041-projections-in-criteria.md describe the limit.
