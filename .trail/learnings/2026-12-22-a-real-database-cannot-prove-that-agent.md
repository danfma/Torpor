---
title: A real database cannot prove that returned row versions reached the right objects
author: Agent
date: 2026-12-22
branch: feat/93-tph-stateless
cost: { minutes: 27, tokens: 561289 }
id: l-5b94268b
scope: repo
status: active
src: agent
touches:
  - docs/adr/0034-table-per-hierarchy-inheritance.md
  - src/Torpor/Sessions/Stateless/HierarchyStatelessWrites.cs
  - src/Torpor/Sessions/Stateless/StatelessWritesOfEntity.cs
  - tests/Torpor.Npgsql.Scenarios/Inheritance/TphStatelessFixtures.cs
  - tests/Torpor.Tests/Sessions/Inheritance/TphStatelessTests.cs
  - tests/Torpor.Tests/Sessions/Stateless/StatelessWorld.cs
  - src/Torpor/Sessions/CompiledCatalog.cs
  - src/Torpor/Sessions/EntityModel.cs
  - src/Torpor/Sessions/EntityStatements.cs
  - src/Torpor/Sessions/Stateless/EntitySlotCache.cs
---

## Decided
Placement of database-generated versions after a grouped batch update is pinned by a scripted test that returns a different version per row. The PostgreSQL scenarios stay, for everything else.

## Tried and ruled out
Checking it against real PostgreSQL: the whole batch runs in one transaction, so every row gets the same xmin and a version written to the wrong object still looks right. The check passed with the placement deliberately broken.

## Watch out
The scripted database records a statement's text only after its execute hook has run, so a hook that decides by the latest recorded text never fires on the statement being executed. A test built that way passed while testing nothing; fail by execution order instead.

In the code: tests/Torpor.Tests/Sessions/Inheritance/TphStatelessTests.cs (scripted versions and driver rejection), ScriptedDriver.OnExecute in tests/Torpor.Tests/Sessions/Fakes/ScriptedDriver.cs.
