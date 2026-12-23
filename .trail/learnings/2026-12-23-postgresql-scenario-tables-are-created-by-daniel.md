---
title: "PostgreSQL scenario tables are created by the shared schema, never from inside a test"
author: Daniel
date: 2026-12-23
branch: feat/99-query-text
cost: { minutes: 80, tokens: 428999 }
id: l-b7dfdf01
scope: repo
status: active
src: agent
touches:
  - src/Torpor.Generators/Contexts/Queries/Text/LiteralReader.cs
  - src/Torpor.Generators/Contexts/Queries/Translation/ConstantResolver.cs
  - src/Torpor.Generators/Contexts/Queries/Translation/CriteriaQuery.cs
  - tests/Torpor.Generators.Tests/Contexts/TextQueryLiteralTests.cs
  - tests/Torpor.Generators.Tests/Contexts/TextQueryNumberColumnTests.cs
  - docs/adr/0023-session-context-and-repositories.md
  - docs/adr/0038-compiled-linq-queries.md
  - plans/developer-journey-8020.md
  - src/Torpor.Generators/Contexts/ContextNames.cs
  - src/Torpor.Generators/Contexts/Queries/CriteriaResult.cs
---

## Decided
A scenario class that needs its own table declares the DDL as a constant and adds it to the shared scenario schema, which creates every table once before the tests run.

## Tried and ruled out
Running CREATE TABLE IF NOT EXISTS from a helper inside the test. It passed on a first run and failed in a later one: tests of one class run in parallel, and PostgreSQL's IF NOT EXISTS is not safe against a concurrent create. It fails with 23505 on pg_type_typname_nsp_index or 42710 "type already exists".

## Watch out
One green run does not show that such a helper is safe.

In the code: tests/Torpor.Npgsql.Scenarios/Database/ScenarioSchema.cs
