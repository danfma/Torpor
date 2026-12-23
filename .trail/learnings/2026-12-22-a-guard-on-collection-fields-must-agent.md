---
title: "A guard on collection fields must act only on the flush and dirty check, because eviction and rebaseline walk the same fields"
author: Agent
date: 2026-12-22
branch: feat/94-many-to-many-dsl
cost: { minutes: 27, tokens: 653635 }
id: l-1f220cf2
scope: repo
status: active
src: agent
touches:
  - tests/Torpor.Tests/Sessions/CollectionEdgesTests.ManyToMany.cs
  - docs/adr/0035-many-to-many-collections.md
  - docs/guide/diagnostics-reference.md
  - src/Torpor.Generators/Mapping/JoinTableNames.cs
  - tests/Torpor.Generators.Tests/Mapping/ManyToManyGeneratorTests.cs
  - src/Torpor.Generators/AnalyzerReleases.Unshipped.md
  - src/Torpor.Generators/Mapping/Emission/AssociationsEmitter.cs
  - src/Torpor.Generators/Mapping/Emission/ManyToManyMemberWriter.cs
  - src/Torpor.Generators/Mapping/Emission/PersistenceEmitter.cs
  - src/Torpor.Generators/Mapping/Emission/TorporRuntime.cs
---

## Decided
Refusing an unsupported collection change happens in the per-entity collection walk, and only for the visits that decide what gets written (flush and its dry run). Loading is refused by putting a list that throws on every use into the field, so no session loader is needed and stateless reads are covered too.

## Watch out
The same generated walk also serves eviction, rebaseline and detaching. A guard that throws on every visit would make those fail for an entity that was only read.
Fake persistences in the catalog-guard tests keep their associations in statics per entity type: two tests that share a type are flaky.

In the code: ManyToManyAttachment, CollectionCascade, UnloadableList; tests/Torpor.Tests/Sessions/CollectionEdgesTests*.cs.
