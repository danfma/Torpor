---
title: A mapping the schema script refuses cannot live in the PostgreSQL scenarios assembly
author: Daniel
date: 2026-12-23
branch: feat/94-many-to-many-loading
cost: { minutes: 16, tokens: 133389 }
id: l-4dd84eff
scope: repo
status: active
src: agent
touches:
  - docs/adr/0026-composite-keys.md
  - docs/adr/0034-table-per-hierarchy-inheritance.md
  - docs/adr/0035-many-to-many-collections.md
  - docs/adr/0040-schema-ddl-generation.md
  - docs/guide/diagnostics-reference.md
  - docs/guide/migrations.md
  - src/Torpor.Generators/Mapping/EntityMap.cs
  - src/Torpor.Generators/Mapping/JoinColumnRules.cs
  - src/Torpor.Generators/Mapping/ReferenceResolver.cs
  - src/Torpor/Sessions/CompiledCatalog.cs
---

## Decided
Scenario mappings that the schema creation script refuses (many-to-many join tables, for now) go in a test library of their own, with its own generated registry, which the scenarios reference. The script scenarios create and validate the schema of the whole registry of the scenarios assembly, so one refused mapping there fails them, and the generator has no way to leave a mapping out of its registry.

## Tried and ruled out
A hand-kept list of the mappings the script accepts: it was removed from the main branch once hierarchies could be scripted, and keeping one again would drift. Relaxing the refusal so the script skips join tables: it would leave a table out without saying so.

## Watch out
The failure only appears in the database suite, not in the unit tests.

In the code: tests/Torpor.Testing.ManyToMany (InternalsVisibleTo the scenarios), tests/Torpor.Npgsql.Scenarios/SchemaCreation/SchemaCreationScenarios.cs.
