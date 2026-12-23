---
title: A null test written under a negation only silences the query warning when it settles the null rows
author: Daniel
date: 2026-12-23
branch: feat/99-query-text
cost: { minutes: 27, tokens: 274191 }
id: l-71bde596
scope: repo
status: active
src: agent
touches:
  - docs/adr/0023-session-context-and-repositories.md
  - docs/guide/diagnostics-reference.md
  - docs/guide/queries.md
  - src/Torpor.Generators/Contexts/ContextColumn.cs
  - src/Torpor.Generators/Contexts/ContextDiagnostics.cs
  - src/Torpor.Generators/Contexts/ContextEntity.cs
  - src/Torpor.Generators/Contexts/Queries/AmbiguousLanguageKind.cs
  - src/Torpor.Generators/Contexts/Queries/CriteriaResult.cs
  - src/Torpor.Generators/Contexts/Queries/Language/QueryReading.cs
  - src/Torpor.Generators/Contexts/Queries/QueryLanguages.cs
---

## Decided
The warning about SQL dropping null rows tells the author of a negated comparison to write the null test beside the negation, not inside it. A null test under the negation silences the warning only if no row with a null column is kept by C# and dropped by SQL, checked with SQL's three truth values over the whole clause.

## Tried and ruled out
Letting any null test of the column in the clause silence the warning: under a negation, the advice to add "or is null" next to the comparison then drops exactly the rows it promised to keep, and "and is not null" keeps them, both silently. Requiring the test to be outside the negation in every case: tests inside that already give the same answer as C# would be warned for nothing.

## Watch out
A change to a warning's advice is worth testing by writing each suggested form and reading the rows PostgreSQL returns.

In the code: `NullSemantics` and `NullRow` under `Contexts/Queries/Translation`; `TextQueryScenarios.TheAdviceForNullRowsKeepsOrDropsThemAsItSays`; ADR-0023 Amendment 4, point 10.
