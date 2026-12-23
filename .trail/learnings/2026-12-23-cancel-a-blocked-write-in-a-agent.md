---
title: "Cancel a blocked write in a test from the server's lock report, never from a timer"
author: Agent
date: 2026-12-23
branch: feat/99-query-functions
cost: { minutes: 1, tokens: 1284 }
id: l-c0a4d56d
scope: repo
status: active
src: agent
touches:
  - tests/Torpor.Npgsql.Scenarios/NpgsqlScenarios.cs
---

## Decided
A scenario cancels a blocked write after the server reports the lock. Discarding the session after a cancel that got no answer is correct behaviour, because the session cannot know whether the write applied, so the fix for such a failure belongs in the test.

## Tried and ruled out
Repetition alone, with the CPU idle and saturated, never reproduced the failure. A cancellation timeout of -1 in the driver did not either. A small proxy that delays the statement did: the cancel overtakes it, the server ignores a cancel while idle, and the driver closes the connection after its default 2 seconds. A token already cancelled when the driver gets the command also gives an error with no SQLSTATE.

## Watch out
A timer in a test can fire before the statement reaches the server, and the symptom is "the session must be discarded" on the next flush, far from the cause.

In the code: `ServerBackends.WaitForLockWaitAsync`; `AssertCancelledWhileBlockedAsync` in `tests/Torpor.Npgsql.Scenarios/NpgsqlScenarios.cs`.
