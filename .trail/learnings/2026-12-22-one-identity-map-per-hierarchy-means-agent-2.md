---
title: One identity map per hierarchy means anything keyed or walked by entity type also meets siblings
author: Agent
date: 2026-12-22
branch: danfma/tph-assoc-fix
cost: { minutes: 1, tokens: 4322 }
id: l-b21fdda5
scope: repo
status: active
replaces: l-ed36f3f7
src: agent
touches:
  - docs/adr/0034-table-per-hierarchy-inheritance.md
  - src/Torpor/Sessions/Collections/QueuedRowRegistry.cs
  - src/Torpor/Sessions/Collections/PersistentBag.cs
  - src/Torpor/Sessions/Collections/IQueuedRowBag.cs
  - src/Torpor/Sessions/Tracking/EntityTrackers.cs
  - src/Torpor/Sessions/Associations/OwnerKeyEdge.cs
  - src/Torpor/Sessions/Associations/CollectionFieldReader.cs
  - src/Torpor/Sessions/Associations/ElementCollectionEdge.cs
  - tests/Torpor.Npgsql.Scenarios/Inheritance/Associations/CatalogVariantMaps.cs
  - tests/Torpor.Npgsql.Scenarios/Inheritance/Associations/TphAssociationScenarios.Ownership.cs
  - tests/Torpor.Npgsql.Scenarios/Inheritance/Associations/TphAssociationScenarios.Refusals.cs
  - tests/Torpor.Npgsql.Scenarios/Inheritance/Associations/Contracts.cs
---

## Decided
In a table-per-hierarchy, code that walks tracked entities or matches them by type must use the entity's runtime type and pass over siblings, never assume the reporting tracker's type, because one identity map holds every subtype of a root.

In the code: QueuedRowRegistry.RemoveEvicted walks the entity's runtime type and its BaseType chain and empties the bucket of each; CollectionFieldReader, ElementCollectionEdge.ReadField and OwnerKeyEdge.Owns answer nothing for a sibling. The same holds for a catalog: a member declared on one subtype (a key-only reference included, through the declaring type of ManyToOneEdge.KeyOnly) says nothing about its siblings.

## Tried and ruled out
Matching unloaded collections by the reporting tracker's generic type: an evicted subtype member stayed queued and came back into the collection when it loaded.

## Watch out
Batch loads and eviction walk the single identity map, so a sibling reaches them only when it is tracked alongside; a test without one passes even with the check removed.
