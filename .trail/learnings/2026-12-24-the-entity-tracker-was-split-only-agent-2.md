---
title: "The entity tracker was split only where a part owns its own state, and the rest stays in one class on purpose"
author: Agent
date: 2026-12-24
branch: refactor/entity-tracker-parts
cost: { minutes: 8, tokens: 44941 }
id: l-ed4097ac
scope: repo
status: active
replaces: l-7334d4fd
src: agent
touches:
  - src/Torpor/Sessions/Tracking/EntityAdmission.cs
  - src/Torpor/Sessions/Tracking/EntityEntryTable.cs
  - src/Torpor/Sessions/Tracking/EntityTracker.ReadOnly.cs
  - src/Torpor/Sessions/Tracking/EntityTracker.cs
  - src/Torpor/Sessions/Tracking/EntityTrackerOfAnyEntity.cs
  - src/Torpor/Sessions/Tracking/EntityTrackerOfEntity.cs
  - src/Torpor/Sessions/Tracking/OwnershipScan.cs
  - src/Torpor/Sessions/Tracking/PendingWriteSearch.cs
---

## Decided
Parts of the tracker move into collaborators that own their state or keep none, held as struct fields or built where used, so a tracker allocates nothing more. Materializing rows, accepting and rejecting writes, the cascade walks, eviction and clearing stay in the tracker: each needs about half of its fields, or costs bytes to move. The one new partial file holds explicit interface implementations.
In the code: ReturnedVersions, OwnershipScan, EntityAdmission, EntryInsert, PendingWriteSearch, TrackingRefusals, EntityTracker.CollectionPorts.cs, under src/Torpor/Sessions/Tracking.

## Tried and ruled out
- Moving accept and reject into a struct holding the pending write count and the returned versions: the struct pads and every tracker grew by 8 bytes, which the allocation tests caught.
- Cutting the class into more partial files to get under the file size aim: it hides the size without separating anything.

## Watch out
An int moved into a struct that also holds a reference stops packing with the other ints of the class.
