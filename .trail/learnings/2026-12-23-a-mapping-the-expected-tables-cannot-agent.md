---
title: "A mapping the expected tables cannot describe makes the create script refuse it, never leave it out"
author: Agent
date: 2026-12-23
branch: feat/101-hierarchy-script
cost: { minutes: 99, tokens: 427489 }
id: l-a24566c2
scope: repo
status: active
src: agent
touches:
  - docs/guide/diagnostics-reference.md
  - src/Torpor.Generators/Mapping/EntityMap.cs
  - src/Torpor.Generators/Mapping/JoinColumnRules.cs
  - src/Torpor.Generators/Mapping/ReferenceResolver.cs
  - tests/Torpor.Generators.Tests/Mapping/SharedColumnRuleTests.cs
  - docs/adr/0035-many-to-many-collections.md
  - docs/adr/0040-schema-ddl-generation.md
  - docs/guide/migrations.md
  - src/Torpor/Sessions/Schema/MappedTables.cs
  - src/Torpor/Sql/Schema/ExpectedTable.cs
---

## Decided
The create script is written from the same expected tables that schema validation reads. When a mapping feature lands before those tables describe it (join tables did), the script has to refuse the mapping by name, because a script that omits a table looks complete and validation does not notice either.
In the code: src/Torpor/Sessions/Schema/MappedTables.cs records what it cannot describe on the expected table, and src/Torpor/Sql/Schema/SchemaRefusals.cs turns it into a refusal.

## Watch out
Describing a new table is not enough to stop refusing it: validation needs only its columns, while the script also needs its primary key, foreign keys and indexes (src/Torpor/Sessions/Schema/ImpliedKeysAndIndexes.cs). An expected table without a primary key is written without one and without an error, because element tables have none.
