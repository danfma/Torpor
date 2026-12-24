---
title: A replaced element list must be superseded when another list is written
author: Daniel
date: 2026-12-24
branch: fix/element-list-given-back
id: l-c3a17ea7
scope: repo
status: active
src: agent
touches:
  - docs/adr/0036-element-collections.md
  - docs/guide/mapping.md
  - src/Torpor/Sessions/Collections/ElementBagDetacher.cs
  - src/Torpor/Sessions/Collections/ElementCollectionLoader.cs
  - src/Torpor/Sessions/Collections/EntityEviction.cs
  - src/Torpor/Sessions/Collections/PersistentElementBag.cs
  - src/Torpor/Sessions/Collections/StoredRowsState.cs
  - tests/Torpor.Npgsql.Scenarios/ElementCollections/ElementCollectionScenarios.cs
  - tests/Torpor.Tests/Sessions/PersistentElementBagTests.cs
---

## Decided
An accepted write of one element bag supersedes every other initialized bag of that owner (ElementBagSnapshots): marked modified with unknown stored rows, so giving it back is an ordinary replacement. Owner deletion or eviction detaches all of them.

## Tried and ruled out
Checking staleness when the field is visited: a check per entity on every clean flush, in two visitors.
Detaching the superseded bag instead: an unread old list would start throwing on read.

## Watch out
A bag may claim StoredRowsState.Empty only if it is in the registry. AdoptAdded used to claim it for a new owner; such a list, replaced before the first flush and given back, sent INSERTs without the DELETE and duplicated rows.
