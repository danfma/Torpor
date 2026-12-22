---
title: "A segfault with no output under Native AOT came from a generic call resolved at run time, not from recursion"
author: Agent
date: 2026-12-22
branch: feat/93-tph-associations
cost: { minutes: 3, tokens: 10272 }
id: l-d5525e42
scope: repo
status: active
src: agent
touches:
  - src/Torpor/Sessions/Tracking/EntityTracker.cs
  - src/Torpor/Sessions/Tracking/EntityTracker.Subtype.cs
---

## Decided
The tracker reads rows through non-generic methods, one per column map, because a generic method reached through a generic virtual call gets its dictionary at run time. There the .NET type loader does not reliably resolve a generic static abstract member, and a persistence that is itself a generic class ended up as a call to address zero. A non-generic method uses the dictionary of the type, which the compiler always emits.

In the code: EntityTracker.Rows.cs holds the calls; TrackerRowDispatchTests scans the IL and fails under the JIT when a generic tracker method calls such a member again. Generated persistences are plain classes and passed before; the hand-written TablePersistence<TEntity, TId, TMap> of the scenarios exposed it, for flat tables too.

Minimal shape that fails on .NET 10 and 11: interface IP<T> { static abstract T Hydrate<C>(C c) where C : struct; } class Tracker<T, P> where P : IP<T> with an override T Materialize<C>(C c) => P.Hydrate(c), called through its generic abstract base. The small program stops with "Generic virtual method pointer lookup failure"; the full suite gets the null pointer instead. Moving P.Hydrate to a non-generic method of Tracker makes both work.

## Tried and ruled out
Moving the call into another generic helper of the tracker without the subtype argument: the suite still crashed, because that helper's dictionary is also built at run time. Taking the subtype out of the virtual method and passing a check object: it still failed in the small program for the same reason.

## Watch out
A debugger stops first on harmless faults near address zero, which the runtime turns into NullReferenceException; the fatal one has the program counter at zero, and the link register gives the caller. Running the scenario filters in parallel processes gives false failures, since each drops the shared tables. Reading the verified identifier is still a generic call and works only because the untracked reader calls it from a non-generic method for both column maps.
