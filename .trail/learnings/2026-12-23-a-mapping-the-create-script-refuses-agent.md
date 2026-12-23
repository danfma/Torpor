---
title: A mapping the create script refuses cannot live in the PostgreSQL scenarios assembly
author: Agent
date: 2026-12-23
branch: feat/94-join-table-schema
cost: { minutes: 20, tokens: 366999 }
id: l-a3c529b7
scope: repo
status: active
replaces: l-4dd84eff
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
The script scenarios create and validate the schema of the whole registry of the scenarios assembly, so one mapping the script refuses there fails them. Such a mapping goes in a test library of its own, with its own registry. Join tables are no longer refused, so a many-to-many may live in either place.

In the code: tests/Torpor.Testing.ManyToMany, tests/Torpor.Npgsql.Scenarios/SchemaCreation/SchemaCreationScenarios.cs.

## Tried and ruled out
A hand-kept list of the mappings the script accepts: it drifts.

## Watch out
The failure only appears in the database suite, not in the unit tests.
