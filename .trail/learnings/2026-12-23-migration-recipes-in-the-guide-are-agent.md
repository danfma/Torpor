---
title: "Migration recipes in the guide are run from the guide text itself, and Atlas is given a folder so hand-added SQL survives a new script"
author: Agent
date: 2026-12-23
branch: docs/101-schema-recipes
cost: { minutes: 51, tokens: 401510 }
id: l-a166a3f5
scope: repo
status: active
src: agent
touches:
  - docs/adr/0029-schema-validation.md
  - docs/adr/0040-schema-ddl-generation.md
  - docs/guide/README.md
  - docs/guide/migrations.md
  - docs/specification.md
  - src/Torpor/Conversion/JsonbDocuments.cs
  - src/Torpor/Sql/Dialects/PostgreSqlDialect.SchemaDdl.cs
  - src/Torpor/Sql/JsonbTypeName.cs
  - src/Torpor/Sql/Schema/ColumnAddress.cs
  - src/Torpor/Sql/Schema/ColumnTypeChoice.cs
---

## Decided
The Atlas recipe uses a folder of SQL files as the desired state: the generated script first, then what a person adds by hand. A shared table's required column that one entity leaves out is fixed with a column default. Recipes are extracted from the guide's code blocks and run as written.

## Tried and ruled out
Dropping the NOT NULL to stop the failing insert: schema validation then reports the column for the entity that maps it. Writing hand additions into the generated script: the snapshot test overwrites it.

## Watch out
Atlas writes a renamed column as a drop and an add. DbUp treats a tagged dollar quote as a variable and refuses the script; an untagged one works.

In the code: docs/guide/migrations.md, "Using a migration tool" and "Two errors to expect".
