---
title: The advice for a query that loses null rows joins the null test to the comparison itself
author: Daniel
date: 2026-12-23
branch: feat/99-query-text
cost: { minutes: 29, tokens: 90092 }
id: l-00e2ac02
scope: repo
status: active
replaces: l-71bde596
src: agent
touches:
  - docs/adr/0034-table-per-hierarchy-inheritance.md
  - docs/adr/0036-element-collections.md
  - docs/guide/diagnostics-reference.md
  - docs/guide/mapping.md
  - docs/guide/queries.md
  - src/Torpor.Generators/Contexts/ContextSelection.cs
  - src/Torpor.Generators/Contexts/KnownEntity.cs
  - src/Torpor.Generators/Mapping/ElementBagMap.cs
  - src/Torpor.Generators/Mapping/ElementBagOwnerRules.cs
  - src/Torpor.Generators/Mapping/ElementTableResolver.cs
---

## Decided
The warning about SQL dropping null rows judges the whole where clause, one nullable column at a time, and tells the author to join the null test to the comparison it points at. Under an odd number of negations the "keep" and "not wanted" tests change places.

## Tried and ruled out
Judging each comparison and silencing on any null test of the column: it warned a clause that C# also empties of null rows, and was silent on one that lost them. Advising a test written outside the negation: beside a negated "other condition or this comparison", it keeps rows the other condition excludes.

## Watch out
A change to a warning's advice is worth testing by writing each suggested form and reading the rows PostgreSQL returns.

In the code: `NullSemantics` and `NullRow` under `Contexts/Queries/Translation`; `TextQueryScenarios.TheAdviceForNullRowsKeepsOrDropsThemAsItSays`; ADR-0038, Decision 4.
