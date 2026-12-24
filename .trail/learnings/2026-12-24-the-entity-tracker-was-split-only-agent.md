---
title: "The entity tracker was split only where a part owns its own state, and each part that stayed has its own reason"
author: Agent
date: 2026-12-24
branch: refactor/entity-tracker-parts
id: l-7334d4fd
scope: repo
status: active
src: agent
touches:
  - src/Torpor/Sessions/Tracking/EntityTracker.cs
  - src/Torpor/Sessions/Tracking/EntityTracker.Rows.cs
  - src/Torpor/Sessions/Tracking/EntityTracker.ReadOnly.cs
  - src/Torpor/Sessions/Tracking/EntityTracker.CollectionPorts.cs
  - src/Torpor/Sessions/Tracking/PendingWriteSearch.cs
  - src/Torpor/Sessions/Tracking/EntityAdmission.cs
  - src/Torpor/Sessions/Tracking/EntryInsert.cs
  - src/Torpor/Sessions/Tracking/OwnershipScan.cs
  - src/Torpor/Sessions/Tracking/ReturnedVersions.cs
  - tests/Torpor.Tests/Sessions/TrackerRowDispatchTests.cs
---

## Decided
Parts of the tracker move into collaborators that own their state or keep none, held as struct fields or built where used, so a tracker allocates nothing more. The one new partial file holds explicit interface implementations.
In the code: ReturnedVersions, OwnershipScan, EntityAdmission, EntryInsert, PendingWriteSearch, TrackingRefusals, EntityTracker.CollectionPorts.cs, under src/Torpor/Sessions/Tracking.

What stayed in the tracker, each for its own reason:
- Accept and reject of writes use about 8 of its 14 fields, and eviction and clearing 6, so a collaborator would mostly be the tracker passed around.
- Row materialization uses few fields, but its generic calls on the persistence must come from non-generic methods of the tracker, because of a Native AOT crash (see EntityTracker.Rows.cs; TrackerRowDispatchTests checks it).
- The write pass of the cascade passes the tracker itself to the collections and interleaves the ownership check.

## Tried and ruled out
- Moving accept and reject into a struct holding the pending write count and the returned versions: it made every tracker 8 bytes bigger.
- Partial files only to reach the size aim: they hide the size without separating anything.

A route nobody has tried: keep the pending write count in the entry table with its other counters, so accept and reject can move out. It needs care, because Evict and Clear forget entries without adjusting that count.

## Watch out
The update scan got 10 to 18% faster, mostly (68 to 87% of the gain) because PendingWriteSearch.FindUpdate receives the entry table as a parameter instead of reading the tracker's field once per entity. Measured by a timed driver without a database, 12 interleaved runs at 1,000 entities, .NET 11, arm64. Do not turn that parameter back into a field read.
