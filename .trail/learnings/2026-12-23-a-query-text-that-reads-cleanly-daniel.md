---
title: "A query text that reads cleanly may still not translate, so advice built from re-reading it must skip calls only the binder can judge"
author: Daniel
date: 2026-12-23
branch: fix/99-query-review-notes
cost: { minutes: 19, tokens: 222414 }
id: l-5d44d152
scope: repo
status: active
src: agent
touches:
  - docs/adr/0041-projections-in-criteria.md
  - docs/guide/diagnostics-reference.md
  - src/Torpor.Generators/Contexts/Queries/Translation/ConstructionAdvice.cs
  - tests/Torpor.Generators.Tests/Contexts/TextQueryDtoSelectionTests.cs
  - src/Torpor.Generators/Contexts/Queries/Translation/ConstructionTargets.cs
  - src/Torpor.Generators/Contexts/Queries/Text/SelectionReader.cs
  - src/Torpor.Generators/Contexts/Queries/Translation/SelectionBinder.cs
  - docs/adr/0023-session-context-and-repositories.md
  - plans/developer-journey-8020.md
  - src/Torpor/Sessions/Queries/Criteria/Computed.cs
---

## Decided
The advice to drop C#'s null-forgiving mark is given only when the call without it can be read as query text, and holds no call written as name.Method(...) on something other than the row. Otherwise the general advice stays.

## Tried and ruled out
Reading the suggested form with the text reader alone. It accepted an argument such as prefix.Trim(), because at that stage it looks like a function of a database schema, so the advice named a form that would be refused next.

## Watch out
The text reader checks shape only. Whether a name is a declared function, a parameter or a converted column is known later, by the binder.

In the code: src/Torpor.Generators/Contexts/Queries/Text/UnsupportedConstructs.cs (IsStoppedByForgivingAlone, MayCallCSharp); ConditionReader.Call, the schema-qualified case.
