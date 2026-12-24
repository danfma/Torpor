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
  - src/Torpor/Sessions/Collections/ElementOwnerChange.cs
  - src/Torpor/Sessions/Collections/ElementCollectionLoader.cs
  - src/Torpor/Sessions/Collections/EntityEviction.cs
  - src/Torpor/Sessions/Collections/PersistentElementBag.cs
  - src/Torpor/Sessions/Collections/StoredRowsState.cs
  - tests/Torpor.Npgsql.Scenarios/ElementCollections/ElementCollectionScenarios.cs
  - tests/Torpor.Tests/Sessions/PersistentElementBagTests.cs
---

## Decided
The element collection loader numbers what happens to an owner (replacement or removal) in a weak table that only those owners enter; each bag compares the loader's counter with the one it saw, and looks its owner up only when the counter moved. A load records nothing.

## Tried and ruled out
Recording every loaded bag per owner and marking the others on a write: a weak table entry per load (about 41 to 328 B), and an unread bag was in no record, so one from before an Evict passed as clean for a re-added owner and nothing was inserted.
Detaching a superseded bag: an unread old list would start throwing on read while its owner is still tracked.

## Watch out
Every path that fills a bag must bring it up to date first, or rows just read pass as stale and are rewritten. A bag may claim StoredRowsState.Empty only from a load or an accepted write: a list adopted for a new owner once did, and duplicated rows when replaced before the first flush and given back.
