---
title: Existing database scenarios test the generated schema by creating it before their own SQL
author: Agent
date: 2026-12-23
branch: feat/101-create-script
cost: { minutes: 20, tokens: 34499 }
id: l-5969490c
scope: repo
status: active
replaces: l-a178c9cc
src: agent
touches:
  - docs/adr/0040-schema-ddl-generation.md
  - docs/guide/migrations.md
  - src/Torpor/Sessions/SessionFactory.cs
  - src/Torpor/Sql/Dialects/PostgreSqlDialect.CatalogNames.cs
  - src/Torpor/Sql/Enums/EnumDdlScript.cs
  - src/Torpor/Sql/Schema/ColumnTypeName.cs
  - src/Torpor/Sql/Schema/SchemaRefusals.cs
  - src/Torpor/Sql/Syntax/ISchemaDdlDialect.cs
  - src/Torpor/Torpor.csproj
  - tests/Torpor.Npgsql.Scenarios/SchemaCreation/FlatScenarioMappings.cs
---

## Decided
To run existing PostgreSQL scenarios on the tables of the create script, the script runs first on a database of its own, and the scenarios' hand-written SQL then runs unchanged: it only creates what is missing, so the generated tables are the ones used. This reuses the scenarios without a second copy of them.

## Tried and ruled out
Trusting green scenarios as proof the generated tables were used: if the script step is skipped, the hand-written SQL creates everything and they still pass. A separate scenario checks for collection indexes that only the script creates.

## Watch out
A hand-built mapping catalog can use a native enum type without registering its enum column, which validation and the hand-written SQL had hidden. The script now refuses such a catalog instead of naming a type it never creates. Generated registries register every enum column.

In the code:
- tests/Torpor.Npgsql.Scenarios/SchemaCreation/GeneratedSchema.cs (registers the missing enum column of ElementCollectionCatalog)
- ScenarioDatabase.CreateBeforeScenarioSchemaAsync
- GeneratedSchemaScenarios
- SchemaRefusals.CheckType
