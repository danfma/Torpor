---
title: "The collection walk serves eviction and rebaseline too, and a read-only mark on a link is voided by the change that undoes it"
author: Daniel
date: 2026-12-23
branch: feat/94-many-to-many-writes
cost: { minutes: 1, tokens: 0 }
id: l-307aca3e
scope: repo
status: active
replaces: l-1f220cf2
src: agent
---

## Decided
The per-entity collection walk serves flush, dirty check, eviction, rebaseline and detaching, so anything added to it must say which visits it acts on.
The flush now writes the join table of a many-to-many: the temporary refusal, its throwing list and the two types that did it are gone.
The marks that say "this link was added or removed while the owner was read-only" are dropped by the collection itself, the moment a later change undoes them.

## Tried and ruled out
Voiding the marks when the flush collects the writes: it sees only the final list, so a remove followed by an add before the same flush kept the mark and the insert was silently lost.

## Watch out
Keep every removal and add path of the collection, Clear included, reporting to the join state. A test with a flush between the two changes does not catch a missed path.
Fake persistences in the catalog-guard tests keep their associations in statics per entity type: two tests that share a type are flaky.

In the code: PersistentBag.Join.cs, OwningJoinOfT.cs (Departed, Arrived); ManyToManyWriteTests.ReadOnlyAndEviction.cs.
