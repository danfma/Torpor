---
title: "A hierarchy with one broken mapping generates no code, so session contexts must give its types no repository"
author: Agent
date: 2026-12-23
branch: feat/93-tph-session-context
cost: { minutes: 1, tokens: 0 }
id: l-6de697bc
scope: repo
status: active
src: agent
---

## Decided
A session context builds nothing for a root or subtype of a hierarchy that was not laid out, the same as for a rejected flat mapping.
## Tried and ruled out
Treating "the root's mapping was read" as enough: the context then named columns and persistence classes that were never generated, adding compiler errors inside generated code on top of the real diagnostic.
## Watch out
Whether an entity has generated code is its HasPersistence flag, not the presence of its map.
