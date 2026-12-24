---
title: "The persistent bag keeps its snapshot fields and its adoption code; the queue and the stateless helpers moved out"
author: Agent
date: 2026-12-24
branch: refactor/persistent-bag-parts
cost: { minutes: 1, tokens: 3029 }
id: l-fba860f7
scope: repo
status: active
src: agent
touches:
  - src/Torpor/Sessions/Collections/PersistentBag.cs
  - src/Torpor/Sessions/Collections/PersistentBag.Ports.cs
  - src/Torpor/Sessions/Collections/QueuedItems.cs
  - src/Torpor/Sessions/Collections/BagMembers.cs
  - src/Torpor/Sessions/Collections/BagBaseline.cs
---

## Decided
The bag's queue is a type of its own that owns mutable state, its members and their flags. The by-instance member operations and the composition of the snapshot are stateless helpers. The snapshot array and the unwritten count stay fields of the bag, and adopting and rebinding stay in the bag.
In the code: QueuedItems, BagMembers, BagBaseline and PersistentBag.Ports.cs under src/Torpor/Sessions/Collections.

## Tried and ruled out
- A struct owning the snapshot array and the count: the count shares a word with the bag's flags, so inside a struct every bag grows. Judged from the object layout and the same growth seen in the tracker, not measured on the bag.
- Moving adoption to its own class: it works on most of the bag's private fields, and the tests call it on the bag.
