---
title: "Join rows are declared by the owning side, not by every type that loads a many-to-many"
author: Daniel
date: 2026-12-23
branch: feat/94-many-to-many-writes
cost: { minutes: 59, tokens: 197128 }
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
A session tracks, per owner, the many-to-many lists that read or wrote its rows. A load only records the list with the rows it read. An accepted flush that wrote a link makes the other loaded lists replace everything if assigned back. Deleting, evicting or clearing the owner detaches all of them. A list never loaded keeps the links it still has to write.

## Tried and ruled out
Declaring them whenever the type has join statements: the statements exist for inverse sides too, so an inverse-only session would pay for kinds it never writes. Taking the kinds from the join list itself: a second mechanism beside the one for element rows.
- Making the other lists stale on load: a plain read then rewrote identical links, which loses extra columns of the join rows.
- Asking at load time whether the owner's field still holds the list: still rewrote links when a list was handed back.
- Treating every accepted flush as a write: a flush that changed no link rewrote later.
- Dropping the whole state of an unloaded list: a queued link to an evicted target was lost silently.
- Detaching only the list in the owner's field on delete or eviction: an older list added back wrote nothing.

## Watch out
A kind no tracker declares is skipped without any error. The same happens if the flush cursor stops reading join kinds from the session list, because trackers answer nothing for them.

In the code: WriteKindSet.JoinRows, EntityAssociations.OwnsJoinTables, the IsJoin branch of PendingWriteCursor.
A list never loaded is not tracked among the owner's lists; the ADR records that limit. Each of these failures needed several swaps of the list and a flush in between, so tests of one replacement do not show them.

In the code: OwningJoin, OwnerGone, Supersede, ADR-0035, ManyToManyWriteTests.ReplacedLists.
