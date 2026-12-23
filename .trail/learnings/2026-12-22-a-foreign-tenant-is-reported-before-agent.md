---
title: "A foreign tenant is reported before a wrong subclass, so a subtype row check must not run ahead of promotion"
author: Agent
date: 2026-12-22
branch: feat/93-tph-criteria
cost: { minutes: 16, tokens: 363330 }
id: l-1000b729
scope: repo
status: active
src: agent
touches:
  - src/Torpor/Sessions/CompiledCatalog.cs
  - src/Torpor/Sessions/EntityModel.cs
  - src/Torpor/Sessions/Queries/Criteria/CriteriaCommandBuilder.cs
  - src/Torpor/Sessions/Queries/Criteria/CriteriaDefinition.cs
  - src/Torpor/Sessions/Queries/Criteria/CriteriaRenderContext.cs
  - src/Torpor/Sessions/Queries/Criteria/IdentifierCriteria.cs
  - src/Torpor/Sessions/Session.cs
  - src/Torpor/Sessions/Stateless/StatelessSession.cs
  - src/Torpor/Sessions/Stateless/SubtypeUntrackedEntities.cs
  - src/Torpor/Sessions/SubclassModel.cs
  - src/Torpor/Sessions/Tracking/EntityTracker.ReadOnly.cs
  - src/Torpor/Sessions/Tracking/EntityTracker.Subtype.cs
---

## Decided
A native query of a table-per-hierarchy subtype checks a tracked row's discriminator before the entry changes, except when the hit promotes a read-only entry. Promotion verifies the tenant first and the discriminator second, so it keeps doing both itself.
A criteria definition and its render context hold one reference to a per-type object that the session factory builds once (table plus optional subclass filter).

A locked hit is the exception: it checks the class before it promotes, as a locked Get does, so there a wrong class is reported first.

## Tried and ruled out
Checking the discriminator on every subtype hit, ahead of the hit handling: an existing test failed, because the wrong-class error replaced the tenant mismatch error for an entry whose tenant had been altered.
Adding the subclass filter and its table as extra fields on the definition and the render context: every read-only and list allocation pin for flat entities rose by 16 bytes per query. The other unit tests stayed green.

## Watch out
Any new pre-mutation check on the unlocked tracked-hit path has to keep that order: a wrong-class error must not hide a tenant violation. The locked hit is the one path that reports the class first.

In the code: HitAs in src/Torpor/Sessions/Tracking/EntityTracker.Subtype.cs; the precedence is pinned in tests/Torpor.Tests/Sessions/Inheritance/TphTrackerAndIdentityTests.cs.
Only the allocation test project catches this, and only in Release. Run it after adding any field to criteria types.

In the code: src/Torpor/Sessions/Queries/Criteria/CriteriaSource.cs; tests/Torpor.Allocations.Tests.
