---
title: "A clean flush walks only the write kinds a tracked type can write, and adds no bytes per session"
author: Agent
date: 2026-12-23
branch: fix/clean-flush-write-kinds
cost: { minutes: 26, tokens: 106768 }
id: l-ed7c0357
scope: repo
status: active
replaces: l-e78c7787
src: agent
touches:
  - tests/Torpor.Tests/Sessions/ElementCollectionSessionTests.WriteKinds.cs
  - tests/Torpor.Tests/Sessions/FlushOrderWriteKindsTests.cs
  - docs/adr/0023-session-context-and-repositories.md
  - docs/adr/0041-projections-in-criteria.md
  - docs/guide/diagnostics-reference.md
  - plans/developer-journey-8020.md
  - src/Torpor.Generators/Contexts/Queries/Language/FunctionTable.cs
  - src/Torpor.Generators/Contexts/Queries/Text/ConditionReader.cs
  - src/Torpor.Generators/Contexts/Queries/Text/Parentheses.cs
  - src/Torpor.Generators/Contexts/Queries/Text/SelectionReader.cs
---

## Decided
The session walks only the write kinds some tracked type can write, because walking every kind slowed every clean flush, also in sessions without element collections. Kinds that only some mappings write get a set of their own (join rows apart from element rows), so a session never pays for another mapping's kinds. The fix may not add bytes to a session.
In the code: WriteKindSet, EntityTracker.PossibleWrites, FlushOrder.WalkOf, PendingWriteCursor, FlushOrderWriteKindsTests.

## Tried and ruled out
- Testing each kind against a mask inside the walk: slower than walking a prebuilt array.
- A per-session list of the trackers that write element rows: grew every session.

## Watch out
- Types that own a collection keep part of the slowdown, in the cascade pass.
- Two builds differ by about a nanosecond on this flush; interleave rounds.
- Check out an A/B scratch worktree at the intended commit: one taken from main's head measured main twice.
