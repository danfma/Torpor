---
title: "Join rows are declared by the owning side, not by every type that loads a many-to-many"
author: Daniel
date: 2026-12-23
branch: feat/94-many-to-many-writes
cost: { minutes: 30, tokens: 126059 }
id: l-e6663fc6
scope: repo
status: active
src: agent
touches:
  - src/Torpor/Sessions/Schema/MappedJoinTable.cs
  - tests/Torpor.Npgsql.Scenarios/SchemaCreation/JoinTableSchemaScenarios.cs
  - tests/Torpor.Tests/Sessions/SchemaCreation/JoinTables/JoinTableHierarchyFixtures.cs
  - tests/Torpor.Tests/Sessions/SchemaCreation/JoinTables/JoinTableSchemaTests.Hierarchies.cs
  - docs/adr/0036-element-collections.md
  - src/Torpor/Sessions/Tracking/FlushOrder.cs
  - tests/Torpor.Tests/Sessions/CascadedElements/Consignment.cs
  - docs/adr/0040-schema-ddl-generation.md
  - docs/guide/mapping.md
  - docs/guide/migrations.md
---

## Decided
The tracker of a type declares join writes only when one of its many-to-many edges owns the table. The join writes live in one session list and are executed from there, but whether a flush walks their kinds is the trackers' answer. The declaration has no default, so a new tracker cannot forget it.

## Tried and ruled out
Declaring them whenever the type has join statements: the statements exist for inverse sides too, so an inverse-only session would pay for kinds it never writes. Taking the kinds from the join list itself: a second mechanism beside the one for element rows.

## Watch out
A kind no tracker declares is skipped without any error. The same happens if the flush cursor stops reading join kinds from the session list, because trackers answer nothing for them.

In the code: WriteKindSet.JoinRows, EntityAssociations.OwnsJoinTables, the IsJoin branch of PendingWriteCursor.
