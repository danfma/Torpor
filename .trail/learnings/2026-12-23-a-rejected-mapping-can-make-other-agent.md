---
title: "A rejected mapping can make other types look unmapped, so judge absence only after accounting for losses"
author: Agent
date: 2026-12-23
branch: feat/93-tph-associations-generator
cost: { minutes: 15, tokens: 271370 }
id: l-550567a3
scope: repo
status: active
src: agent
touches:
  - src/Torpor.Generators/Mapping/HierarchyResolver.cs
  - tests/Torpor.Generators.Tests/Mapping/TphAssociationGeneratorTests.Subtypes.cs
  - docs/adr/0034-table-per-hierarchy-inheritance.md
  - docs/guide/diagnostics-reference.md
  - docs/guide/mapping.md
  - tests/Torpor.Generators.Tests/Docs/MappingGuideTests.cs
  - tests/Torpor.Generators.Tests/Torpor.Generators.Tests.csproj
  - src/Torpor.Generators/Mapping/ElementBagOwnerRules.cs
  - src/Torpor.Generators/Mapping/Emission/HierarchyLayout.cs
  - src/Torpor.Generators/Mapping/EntityMap.cs
---

## Decided
In a table-per-hierarchy, an abstract class is only referable when a concrete class below it survived. When a subclass mapping is rejected for its own error, the classes above it are treated as rejected (quietly), not as missing, so the user sees one diagnostic instead of false "not mapped" ones. A generated class name is likewise reserved only when the class is really generated, which for a subclass is known only after the hierarchy is resolved.

## Tried and ruled out
Judging from the surviving concrete subclasses alone: it reported every reference and collection of the class in between as unmapped.

## Watch out
Rules that depend on inherited associations cannot run while one mapping is read; the reader records the fact and the hierarchy pass decides.

In the code: HierarchyResolver.EntitiesOf, SubclassMap.TakenAssociationsNamespace, HierarchySubtypeChecks.
