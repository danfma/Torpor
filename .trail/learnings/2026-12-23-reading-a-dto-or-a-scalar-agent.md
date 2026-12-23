---
title: Reading a DTO or a scalar from native SQL skips a converter whose domain type the driver already knows
author: Agent
date: 2026-12-23
branch: docs/adr-0041-projections
cost: { minutes: 10, tokens: 357325 }
id: l-42e2b0bd
scope: repo
status: active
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
ADR-0041 (proposed) has criteria projections convert each value with the column's own reader, not by CLR type.

In the code: a converter such as string to string is DomainRegistration.None in Mapping/EntityMap.cs, so it applies to its mapped column only. A probe with a reversing converter gave "abc" from Get and "cba" from both an AliasToBean DTO and List<string>(), with no error.

## Tried and ruled out
Reusing the AliasToBean reader unchanged for criteria projections: it converts by type, so those columns would come back as stored.

## Watch out
Native SQL has no column identity, so this stays true for [Sql] and CreateSQLQuery results.
