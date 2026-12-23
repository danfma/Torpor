---
title: "Cancel a blocked write in a test from the server's lock report, never from a timer"
author: Agent
date: 2026-12-23
branch: feat/99-query-functions
cost: { minutes: 2, tokens: 98754 }
id: l-c0a4d56d
scope: repo
status: active
src: agent
touches:
  - tests/Torpor.Npgsql.Scenarios/NpgsqlScenarios.cs
  - docs/adr/0023-session-context-and-repositories.md
  - docs/guide/queries.md
  - src/Torpor.Generators/Contexts/Queries/Language/FunctionSignature.cs
  - src/Torpor.Generators/Contexts/Queries/Sql/SqlTemplateBinder.cs
  - src/Torpor.Generators/Contexts/Queries/Text/UnsupportedConstructs.cs
  - src/Torpor.Generators/Contexts/Queries/Translation/ArgumentPosition.cs
  - src/Torpor.Generators/Contexts/Queries/Translation/ArgumentRules.cs
  - src/Torpor.Generators/Contexts/Queries/Translation/ConstantResolver.cs
  - src/Torpor.Generators/Contexts/Queries/Translation/FunctionBinder.cs
---

## Decided
A scenario cancels a blocked write after the server reports the lock. Discarding the session after a cancel that got no answer is correct behaviour, because the session cannot know whether the write applied, so the fix for such a failure belongs in the test.
When a declared database function is refused, a query that may have meant it reports only the declaration. That is decided once, where the query's findings are turned into the result: the call lookup only marks the query.

## Tried and ruled out
Repetition alone, with the CPU idle and saturated, never reproduced the failure. A cancellation timeout of -1 in the driver did not either. A small proxy that delays the statement did: the cancel overtakes it, the server ignores a cancel while idle, and the driver closes the connection after its default 2 seconds. A token already cancelled when the driver gets the command also gives an error with no SQLSTATE.
Silencing at each argument type check. Two review rounds kept finding paths that skipped it (literals, enum constants, the coalesce fallback, how the result is used), each adding a second error.

## Watch out
A timer in a test can fire before the statement reaches the server, and the symptom is "the session must be discarded" on the next flush, far from the cause.

In the code: `ServerBackends.WaitForLockWaitAsync`; `AssertCancelledWhileBlockedAsync` in `tests/Torpor.Npgsql.Scenarios/NpgsqlScenarios.cs`.
Any other mistake in such a query shows only after the declaration is fixed. The build still fails on the declaration.

In the code: QueryBinding.MayCallARefusedDeclaration, set in FunctionSignatures.Of and read in QueryBinder.
