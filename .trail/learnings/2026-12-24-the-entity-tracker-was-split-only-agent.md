---
title: "The entity tracker was split only where a part owns its own state, and the rest stays in one class on purpose"
author: Agent
date: 2026-12-24
branch: refactor/entity-tracker-parts
cost: { minutes: 28, tokens: 91672 }
id: l-7334d4fd
scope: repo
status: active
src: agent
touches:
  - src/Torpor/Sessions/Tracking/EntityTracker.CollectionPorts.cs
  - src/Torpor/Sessions/Tracking/EntityTracker.cs
  - src/Torpor/Sessions/Tracking/OwnershipScan.cs
  - src/Torpor/Sessions/Tracking/PendingWriteSearch.cs
  - src/Torpor/Sessions/Tracking/EntityAdmission.cs
  - src/Torpor/Sessions/Tracking/StagedEntities.cs
  - src/Torpor/Sessions/Tracking/EntryInsert.cs
  - src/Torpor/Sessions/Tracking/OwnerLinks.cs
  - src/Torpor/Sessions/Tracking/EntityTracker.ReadOnly.cs
  - src/Torpor/Sessions/Tracking/EntityTracker.Subtype.cs
---

## Decided
Parts of the tracker move into collaborators that own their state or keep none, held as struct fields or built where used, so a tracker allocates nothing more. Materializing rows, accepting and rejecting writes, the cascade walks, eviction and clearing stay in the tracker: each needs about half of its fields, so moving them would only pass the tracker around. The one new partial file holds explicit interface implementations.
In the code: ReturnedVersions, OwnershipScan, EntityAdmission, EntryInsert, PendingWriteSearch, TrackingRefusals, EntityTracker.CollectionPorts.cs, under src/Torpor/Sessions/Tracking.

## Tried and ruled out
Cutting the class into more partial files to get under the file size aim: it hides the size without separating anything.

## Watch out
The tracker's size is pinned by the allocation tests, so a new field or a struct that pads differently fails them.
