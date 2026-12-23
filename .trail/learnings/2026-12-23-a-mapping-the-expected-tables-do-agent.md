---
title: "A mapping the expected tables do not describe makes the create script refuse it, never leave it out"
author: Agent
date: 2026-12-23
branch: feat/101-hierarchy-script
cost: { minutes: 17, tokens: 34818 }
id: l-fa5b8faf
scope: repo
status: active
replaces: l-a24566c2
src: agent
touches:
  - README.md
  - docs/adr/0040-schema-ddl-generation.md
  - docs/guide/migrations.md
  - docs/specification.md
  - src/Torpor/Conversion/JsonbDocuments.cs
  - src/Torpor/Sessions/CompiledCatalog.cs
  - src/Torpor/Sessions/Schema/ImpliedKeysAndIndexes.cs
  - src/Torpor/Sessions/SessionFactory.cs
  - src/Torpor/Sql/DdlStatement.cs
  - src/Torpor/Sql/Dialects/PostgreSqlDialect.CatalogNames.cs
---

## Decided
The create script is written from the same expected tables that schema validation reads. A mapping feature that lands before those tables describe it (the join table of a many-to-many) is refused by name, because a script that omits a table looks complete and validation does not notice either.
In the code: CompiledCatalog.JoinTables() lists the join tables and SchemaRefusals.CheckJoinTables refuses each one (src/Torpor/Sql/Schema/SchemaRefusals.cs).

## Watch out
Describing a new table is not enough to stop refusing it: validation needs only its columns, while the script also needs its primary key, foreign keys and indexes (src/Torpor/Sessions/Schema/ImpliedKeysAndIndexes.cs). An expected table without a primary key is written without one and without an error, because element tables have none.
