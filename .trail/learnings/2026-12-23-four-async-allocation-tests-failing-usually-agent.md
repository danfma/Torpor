---
title: "Four async allocation tests failing usually means the run was a Debug build, not a regression"
author: Agent
date: 2026-12-23
branch: feat/94-many-to-many-dsl
cost: { minutes: 58, tokens: 552683 }
id: l-eae36ea6
scope: repo
status: active
src: agent
touches:
  - docs/adr/0029-schema-validation.md
  - docs/adr/0034-table-per-hierarchy-inheritance.md
  - docs/adr/0040-schema-ddl-generation.md
  - docs/guide/migrations.md
  - src/Torpor/Sessions/Associations/Association.cs
  - src/Torpor/Sessions/Associations/ChildSelection.cs
  - src/Torpor/Sessions/Associations/CollectionEdges.cs
  - src/Torpor/Sessions/Associations/CollectionFieldReader.cs
  - src/Torpor/Sessions/Associations/ElementCollectionAssociation.cs
  - src/Torpor/Sessions/Associations/ElementCollectionEdge.cs
---

## Decided
The allocation tests are judged in a Release build only. A Debug run fails four of them on the main branch too.

## Tried and ruled out
Treating the four failures as flakiness: ten Release runs on a branch and ten on main had no failure, while one Debug run of each failed the same four.

## Watch out
`dotnet test` without `-c Release` builds Debug.

In the code:
`AnAsyncFlushWithTheStatementLogOffAllocatesExactlyItsPinnedBytes` and `AnAsyncReadWithTheStatementLogOffAllocatesExactlyItsPinnedBytes` in `tests/Torpor.Allocations.Tests`, each on net10.0 and net11.0.
