---
title: Every accepted element list write and owner removal must be numbered
author: Daniel
date: 2026-12-24
branch: fix/element-list-given-back
id: l-04036d00
scope: repo
status: active
replaces: l-c3a17ea7
src: agent
touches:
  - docs/adr/0035-many-to-many-collections.md
  - docs/adr/0036-element-collections.md
  - docs/guide/mapping.md
  - src/Torpor/Sessions/Collections/CollectionCascadePass.cs
  - src/Torpor/Sessions/Collections/UntrackedOwnerCollections.cs
  - src/Torpor/Sessions/Collections/ElementCollectionLoader.cs
  - src/Torpor/Sessions/Collections/ElementOwnerChanges.cs
  - src/Torpor/Sessions/Collections/EntityEviction.cs
  - src/Torpor/Sessions/Collections/IElementCollectionBag.cs
  - src/Torpor/Sessions/Collections/PersistentElementBag.cs
---

## Decided
The element collection loader numbers every accepted list write and every removal of an owner (ElementOwnerChanges); each bag compares the counter with the one it saw, and looks its owner up only when it moved. A load records nothing.

## Tried and ruled out
Recording every loaded bag per owner and marking the others on a write: a weak table entry per load, and an unread bag was in no record, so one from before an Evict passed as clean.
Recording only writes that replaced unknown rows, plus watching unread foreign lists: a promotion unloads a bag without a write, so the next write numbered nothing and an older list stayed clean (silent loss).
Detaching a superseded bag: an unread old list would start throwing on read while its owner is still tracked.

## Watch out
Every path that fills a bag must bring it up to date first, or rows just read pass as stale and are rewritten. The random test ElementListRandomTests only reaches the delicate sequences while removals stay rare: an owner already removed once is on record.
