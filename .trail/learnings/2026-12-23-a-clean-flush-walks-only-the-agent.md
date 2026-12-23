---
title: "A clean flush walks only the write kinds a tracked type can write, and adds no bytes per session"
author: Agent
date: 2026-12-23
branch: fix/clean-flush-write-kinds
cost: { minutes: 20, tokens: 109484 }
id: l-e78c7787
scope: repo
status: active
src: agent
touches:
  - docs/adr/0040-schema-ddl-generation.md
  - docs/guide/migrations.md
  - src/Torpor/Sql/Dialects/PostgreSqlDialect.CatalogNames.cs
  - src/Torpor/Sql/Schema/SchemaCreationPlan.cs
  - src/Torpor/Sql/Syntax/ISchemaDdlDialect.cs
  - tests/Torpor.Npgsql.Scenarios/SchemaCreation/SchemaCreationScenarios.cs
  - tests/Torpor.Npgsql.Scenarios/SchemaCreation/ScriptedEntities.cs
  - tests/Torpor.Npgsql.Scenarios/SchemaCreation/ScriptedMappings.cs
  - tests/Torpor.Tests/Sessions/SchemaCreation/CitextDialect.cs
  - tests/Torpor.Tests/Sessions/SchemaCreation/SchemaCreationScriptTests.cs
---

## Decided
The element-collection work made every clean flush slower, including sessions with no element collection, because each flush asked every tracker for two more write kinds. The session now walks only the kinds that some tracked type can write, known when a tracker is created. A new kind that only some mappings can write (join rows, say) belongs in a set of its own or in the collection set, never in the entity-row set.
The fix must not add bytes to a session either. A list of the trackers that write collection rows and a stored walk array were dropped for that reason: they grew every session, flat ones too.
In the code: WriteKindSet, EntityTracker.PossibleWrites, FlushOrder.WalkOf, PendingWriteCursor, FlushOrderWriteKindsTests (counts tracker visits, so CI catches this without timing).

## Tried and ruled out
- Testing each kind against a mask inside the walk: clearly slower than walking a prebuilt array of the possible kinds.
- Moving the settlement code into a separate non-inlined method: no reliable gain.
- Removing the per-entity element-write read or the new cascade collection fields alone: no measurable effect on the clean flush.

## Watch out
- Part of the slowdown stays for types that own a collection: it sits in the cascade pass (its try block and the settlement calls), each part close to the noise between builds.
- Builds differ by about a nanosecond on this flush, so remove one suspect at a time and interleave rounds.
- A scratch worktree for an A/B run must be checked out at the intended commit. One taken from main's head reported "no gain" while measuring main twice.
