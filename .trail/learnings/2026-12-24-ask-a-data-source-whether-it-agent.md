---
title: "Ask a data source whether it writes arrays with a command that cannot be sent, so nothing reaches the database"
author: Agent
date: 2026-12-24
branch: perf/202-unnest-join-writes-build
cost: { minutes: 79, tokens: 1043629 }
id: l-5b2612a9
scope: repo
status: active
src: agent
touches:
  - tests/Torpor.Npgsql.Scenarios/ManyToMany/Arrays/JaMappings.cs
  - tests/Torpor.Npgsql.Scenarios/ManyToMany/Arrays/JaModel.cs
  - tests/Torpor.Npgsql.Scenarios/ManyToMany/ManyToManyScenarios.Arrays.cs
  - tests/Torpor.Npgsql.Scenarios/ManyToMany/ManyToManyScenarios.cs
  - src/Torpor/Sessions/Connections/OwnedConnection.cs
  - src/Torpor/Sessions/Connections/SessionConnection.cs
  - src/Torpor/Sessions/Connections/SuppliedConnection.cs
  - src/Torpor/Sessions/EntityStatements.cs
  - src/Torpor/Sessions/Joins/Coalescing/ArrayBindingSupport.cs
  - src/Torpor/Sessions/Joins/Coalescing/JoinArrayCommand.cs
---

## Decided
Before a flush groups join writes into array parameters, Torpor asks the driver with a SELECT holding an empty array parameter and then an output parameter, which Npgsql refuses in a positional statement. Both refusals happen while parameters are prepared, so nothing is sent and the caller's transaction stays usable. A second command with a type no driver writes proves the driver still checks in that order; if not, the answer is "no arrays". The answer is cached per data source (per connection when the application supplied it). No new public member.
The join grouping keeps which command writes each link beside the join writes, not inside them; write executions keep their original code path and add a separate branch for a source that reads its own rows; the async flush learns "a delete was grouped" from a property instead of a local and a new awaiter.
What a supplied connection answers is remembered per connection object, so a fresh connection per unit of work would pay the two refused commands every time. An unasked supplied connection groups only from 50 links.

## Tried and ruled out
Try the array statement and fall back on failure: ruled out by the task inside the user's transaction. A public option or provider member declaring array support: not needed, and it would need the owner's decision.
A Command property on the join write record, a local plus ValueTask<bool> awaiter in the async flush, and passing the pending write into the returned-row reader: the first two cost 56 to 248 bytes per flush below the threshold. The allocation tests passed anyway; only a real flush against PostgreSQL, main against branch, showed it.
Asking on every new supplied connection made small grouped flushes 16 to 20% slower than a command per link; only a measurement with a new connection per flush shows it. Remembering by connection string: two data sources can share one string and differ in array support.
A test with two entity types declaring one join table cannot exist: the mapping generator rejects it, so a join table has one set of statements.

## Watch out
Npgsql resolves the array parameter before it looks at the output one, which is the whole trick: a driver upgrade that reorders this silently turns grouping off (the scenarios that expect one unnest statement then fail). Checked on Npgsql 11.0.0, JIT and Native AOT. A fake driver must answer the two probes by their order, not by the last value bound, because both commands are built before either runs.

In the code:
src/Torpor/Sessions/Joins/Coalescing/ArrayBindingSupport.cs; SessionConnection.ArraySupportKey.
A collection expression used as an empty fallback ([]) allocates a list on each call. Fields and locals that live across an await grow the boxed state machine.

JoinArrayGrouping.CommandAt, JoinWriteSource.ReadsLinks, WriteSource.ReadsOwnRows.
A session on a supplied connection also needs a supplied transaction, one per unit of work.

JoinArrayThresholds.WorthAsking, JoinCoalescing, ArrayBindingSupport, TORP0176.
