---
title: "In a hierarchy, what a mapping target references is every type's references, which is only right for flush ordering"
author: Agent
date: 2026-12-23
branch: feat/93-tph-associations-generator
cost: { minutes: 27, tokens: 95281 }
id: l-dfa0a37d
scope: repo
status: active
src: agent
touches:
  - docs/guide/diagnostics-reference.md
  - src/Torpor.Generators/Mapping/ReferenceResolver.cs
  - src/Torpor.Generators/Mapping/SharedBackReferences.cs
  - tests/Torpor.Generators.Tests/Mapping/TphAssociationGeneratorTests.cs
  - docs/adr/0034-table-per-hierarchy-inheritance.md
  - src/Torpor.Generators/Mapping/ElementBagOwnerRules.cs
  - src/Torpor.Generators/Mapping/Emission/AssociationsTarget.cs
  - src/Torpor.Generators/Mapping/Emission/HierarchyPersistenceEmitter.cs
  - src/Torpor.Generators/Mapping/Emission/ReferenceMemberWriter.cs
  - src/Torpor.Generators/Mapping/HierarchyModel.cs
---

## Decided
A rule about what a row of a collection's member can hold must be computed from that member's own, inherited and descendant references, not from the reference list of the target.

## Tried and ruled out
Reusing the target's reference list for the key-owning collection refusal: it holds every type's references so that cycles are found per hierarchy, so a sibling's reference refused a mapping the runtime accepts. Tests did not catch it; a cold review did.

## Watch out
Checks written for the root mapping path are not run for subclass mappings by themselves. The related-collections refusal was missed there the same way.

In the code: ReferenceTarget.References versus BackReferences and Lineage, ReferenceResolver.ReferencesOfRows, ResolveSubclass.
