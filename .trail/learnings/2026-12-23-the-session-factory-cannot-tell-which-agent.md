---
title: "The session factory cannot tell which concrete type a hierarchy type tag stands for, so two catalog checks stay conservative"
author: Agent
date: 2026-12-23
branch: danfma/tph-assoc-final
cost: { minutes: 10, tokens: 229216 }
id: l-1014c477
scope: repo
status: active
src: agent
---

## Decided
The owner key of a collection of one subtype must be nullable or have a default even when no insert omits it, and a subtype named as the declaring type of a reference is taken as given. The coordinator ruled out new public API in the runtime slice; the ADR lists the accessor that would lift both limits, open for the owner.

## Tried and ruled out
Counting the discriminator values of the collection's child filter against the number of concrete types: a hand-written filter may list aliases, so the count can be wrong.

## Watch out
Only an instance gives a type tag, and the factory has none, so no check at factory build can ask which columns a given subtype inserts.

In the code: IEntityPersistence, HierarchyRoots, CompiledCatalog.ExpectedTables, ADR-0034 section 4.2.
