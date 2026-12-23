---
title: "A join table is validated and scripted from the same statements that read it, and a new table needs keys as well as columns"
author: Agent
date: 2026-12-23
branch: feat/94-join-table-schema
cost: { minutes: 20, tokens: 366999 }
id: l-8a2a5f90
scope: repo
status: active
replaces: l-fa5b8faf
src: agent
touches:
  - src/Torpor/Sessions/EntityStatements.cs
  - tests/Torpor.Npgsql.AotTests/EnvironmentJoinTableSchemaScenarios.cs
  - tests/Torpor.Npgsql.IntegrationTests/ContainerJoinTableSchemaScenarios.cs
  - tests/Torpor.Npgsql.Scenarios/SchemaCreation/JoinTableMappings.cs
  - tests/Torpor.Npgsql.Scenarios/SchemaCreation/JoinTableSchemaScenarios.cs
  - tests/Torpor.Testing.ManyToMany/Torpor.Testing.ManyToMany.csproj
  - src/Torpor/Sessions/CompiledCatalog.cs
  - src/Torpor/Sessions/Schema/ImpliedKeysAndIndexes.cs
  - src/Torpor/Sessions/Schema/MappedJoinTable.cs
  - src/Torpor/Sessions/Schema/MappedTables.cs
---

## Decided
Schema validation and the create script both describe the join table of each owning many-to-many, taken from the statements Torpor already uses to read it, so the columns, shared columns and tenant column cannot drift. The script no longer refuses a many-to-many.

Any other mapping feature the expected tables do not describe yet is still refused by name, never left out: a script that omits a table looks complete and validation does not notice either.

In the code: Torpor.Sessions.Schema.MappedJoinTable lists the tables; MappedTables adds their columns and ImpliedKeysAndIndexes their keys.

## Tried and ruled out
Deriving the columns again from the edge declarations: it would repeat the rules for shared columns and the default tenant column that the join statements already apply.

## Watch out
Describing a new table is not enough to script it: validation needs only columns, the script also needs a primary key, foreign keys and indexes. An expected table without a primary key is written without one and without an error, because element tables have none.
