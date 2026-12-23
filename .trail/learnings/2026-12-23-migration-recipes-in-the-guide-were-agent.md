---
title: "Migration recipes in the guide were run once by hand from the guide text, and Atlas is given a folder so hand-added SQL survives a new script"
author: Agent
date: 2026-12-23
branch: docs/101-schema-recipes
cost: { minutes: 18, tokens: 43707 }
id: l-8424df0d
scope: repo
status: active
replaces: l-a166a3f5
src: agent
touches:
  - docs/adr/0040-schema-ddl-generation.md
  - docs/guide/migrations.md
  - src/Torpor/Sql/Dialects/PostgreSqlDialect.CatalogNames.cs
  - src/Torpor/Sql/Schema/SchemaRefusals.cs
  - src/Torpor/Sql/Syntax/ISchemaDdlDialect.cs
  - src/Torpor/Torpor.csproj
  - tests/Torpor.Npgsql.IntegrationTests/FlatScenarioMappingsTests.cs
  - tests/Torpor.Npgsql.Scenarios/SchemaCreation/FlatScenarioMappings.cs
  - tests/Torpor.Npgsql.Scenarios/SchemaCreation/SchemaCreationScenarios.cs
  - tests/Torpor.Tests/Sessions/SchemaCreation/CitextDialect.cs
---

## Decided
The Atlas recipe uses a folder of SQL files as the desired state: the generated script first, then what a person adds by hand. A shared table's required column that one entity leaves out is fixed with a column default. Each recipe was run once, by hand, from the text of the guide's code blocks. Nothing reruns them: after editing one, run it again.

## Tried and ruled out
Dropping the NOT NULL to stop the failing insert: schema validation then reports the column for the entity that maps it. Writing hand additions into the generated script: the snapshot test overwrites it.

## Watch out
Atlas writes a renamed column as a drop and an add, and refuses an edited migration folder until it is hashed again. DbUp treats a tagged dollar quote as a variable and refuses the script; an untagged one works.

In the code: docs/guide/migrations.md, "Using a migration tool" and "Two errors to expect".
