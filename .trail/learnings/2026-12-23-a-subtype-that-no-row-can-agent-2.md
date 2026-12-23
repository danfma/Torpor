---
title: "A subtype that no row can be of still counts as mapped, so each place that treats mapped types as entities must rule it out"
author: Agent
date: 2026-12-23
branch: feat/93-tph-session-context
cost: { minutes: 12, tokens: 41616 }
id: l-4fe77605
scope: repo
status: active
replaces: l-068781d1
src: agent
---

## Decided
An abstract subtype with no concrete type below it stays known as mapped, so a parameter of that type is still refused as an entity. But it cannot be an aggregate, and neither a signature query nor a hand-written SQL query can return it: each is a build error with its own reason. SQL text cannot name it.
A subtype in a context lists no component types of its own: the root lists those of every subtype and is always searched with it.
Why: treating it as any mapped entity compiled a query that threw every time it ran, while the main branch had refused the same code at build. A per-subtype component list was a copy that changed no result.

## Tried and ruled out
Dropping the subtype's override and letting it keep the root's component list: the root's list includes every subtype's components, so a sibling's new component re-emits the context and the incremental cache test fails. The list has to be empty, not inherited.

In the code: KnownEntity.WithoutRows, ContextSelection.RowlessRows and MappedRows, RowlessResult.RefusalOf, ContextEntity.Of for a subtype, test OnlyAnEditOfWhatASubtypeHasChangesWhatItsContextSelects.
