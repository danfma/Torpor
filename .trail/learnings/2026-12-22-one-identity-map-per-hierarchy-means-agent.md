---
title: One identity map per hierarchy means anything keyed or walked by entity type also meets siblings
author: Agent
date: 2026-12-22
branch: feat/93-tph-associations
cost: { minutes: 30, tokens: 366915 }
id: l-ed36f3f7
scope: repo
status: active
src: agent
touches:
  - docs/adr/0034-table-per-hierarchy-inheritance.md
  - tests/Torpor.Npgsql.Scenarios/Inheritance/Associations/RefusedMaps.cs
  - tests/Torpor.Npgsql.Scenarios/Inheritance/Associations/TphAssociationScenarios.Refusals.cs
  - src/Torpor/Sessions/Loading/ReferenceFetch.cs
  - tests/Torpor.Npgsql.Scenarios/Inheritance/Associations/TphAssociationScenarios.Ownership.cs
  - src/Torpor/Sessions/Collections/IQueuedRowBag.cs
  - src/Torpor/Sessions/Collections/PersistentBag.cs
  - src/Torpor/Sessions/Collections/QueuedRowRegistry.cs
  - src/Torpor/Sessions/Tracking/EntityTrackers.cs
  - tests/Torpor.Npgsql.Scenarios/Inheritance/Associations/Contracts.cs
---

## Decided
In a table-per-hierarchy, code that walks tracked entities or matches them by type must use the entity's runtime type and pass over siblings, never assume the reporting tracker's type.

In the code: QueuedRowRegistry.RemoveEvicted matches buckets with IsInstanceOfType; CollectionFieldReader, ElementCollectionEdge.ReadField and OwnerKeyEdge.Owns answer nothing for a sibling.

## Tried and ruled out
Matching unloaded collections by the reporting tracker's generic type: an evicted subtype member stayed queued and came back into the collection when it loaded.

## Watch out
Batch loads and eviction walk the single identity map, so a sibling reaches them only when it is tracked alongside; a test without one passes even with the check removed.
