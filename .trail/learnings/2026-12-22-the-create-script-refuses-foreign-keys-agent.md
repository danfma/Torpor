---
title: The create script refuses foreign keys over two database types because the generator only compares driver types
author: Agent
date: 2026-12-22
branch: feat/101-create-script
cost: { minutes: 12, tokens: 197570 }
id: l-affdabda
scope: repo
status: active
src: agent
touches:
  - src/Torpor/Sql/Enums/EnumDdlPlan.cs
  - src/Torpor/Sql/Schema/SchemaCreationPlan.cs
  - src/Torpor/Sql/Schema/SchemaRefusals.cs
  - tests/Torpor.Npgsql.Scenarios/SchemaCreation/SchemaCreationScenarios.cs
  - tests/Torpor.Tests/Sessions/SchemaCreation/SchemaCreationRefusalTests.cs
  - tests/Torpor.Tests/Sessions/SchemaCreation/SchemaCreationScriptTests.cs
  - tests/Torpor.Tests/Sql/Enums/EnumDdlTests.cs
  - tests/Torpor.Tests/Sql/Syntax/PublicSyntaxContractTests.cs
---

## Decided
The create script compares the two columns of every foreign key pair and refuses a difference. The check is in the script, not in the generator: the generator was left as it is and the gap reported to the coordinator.

## Tried and ruled out
Relying on the generator's shared-column diagnostic: a native enum and a plain text column are both string to the driver, so it accepts the mapping and PostgreSQL stops the script with error 42804.

## Watch out
Sharing a reference column with a plain field is already refused by the generator (TORP0117), so the case only reproduces when the shared column is a key leaf of the referencing entity.

In the code: SchemaRefusals.CheckForeignKeys, ReferenceResolver.CompositeResolved.
