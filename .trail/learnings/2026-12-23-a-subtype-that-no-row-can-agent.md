---
title: "A subtype that no row can be of still counts as mapped, so each place that treats mapped types as entities must rule it out"
author: Agent
date: 2026-12-23
branch: feat/93-tph-session-context
cost: { minutes: 10, tokens: 162551 }
id: l-068781d1
scope: repo
status: active
src: agent
touches:
  - docs/guide/queries.md
  - tests/Torpor.Generators.Tests/Contexts/HierarchyContextHarness.cs
  - tests/Torpor.Generators.Tests/Mapping/TphUnsupportedFeatureTests.cs
  - tests/Torpor.Npgsql.Scenarios/Inheritance/Mapped/TphContextScenarios.cs
  - src/Torpor.Generators/Contexts/ContextEntity.cs
  - src/Torpor.Generators/Mapping/ComponentMembers.cs
  - src/Torpor.Generators/Mapping/EntityMap.cs
  - docs/adr/0034-table-per-hierarchy-inheritance.md
  - docs/guide/diagnostics-reference.md
  - src/Torpor.Generators/Contexts/Binding/AggregateRules.cs
---

## Decided
An abstract subtype with no concrete type below it stays known as mapped, so a parameter of that type is still refused as an entity. But it cannot be an aggregate, and a hand-written SQL query cannot return it: both are build errors with their own reason.
Why: treating it as any mapped entity compiled a query that threw every time it ran, while the main branch had refused the same code at build.

## Tried and ruled out
Recomputing nothing for a subtype's component types and keeping the root's: it looks harmless in output, but the root's list includes every subtype's components, so a sibling's new component re-emits the context and the incremental cache test fails.

## Watch out
A repository signature query that returns such a type is refused only as "another entity", whose advice cannot be followed. It fails the build, so it was left as is.

In the code: KnownEntity.WithoutRows, ContextSelection.RowlessRows and MappedRows, SqlQueryBinder.RowlessRefusalOf, ContextEntity.ComponentsOf, test OnlyAnEditOfWhatASubtypeHasChangesWhatItsContextSelects.
