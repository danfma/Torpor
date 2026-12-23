---
title: "A query text that reads cleanly may still not translate, so advice to drop a C# mark is given only for plain shapes"
author: Daniel
date: 2026-12-23
branch: fix/99-query-review-notes
cost: { minutes: 4, tokens: 21371 }
id: l-1890d9d8
scope: repo
status: active
replaces: l-5d44d152
src: agent
touches:
  - src/Torpor.Generators/Contexts/Queries/Text/UnsupportedConstructs.cs
---

## Decided
The advice to drop C#'s null-forgiving mark is given only for a string method on a member of the row, with parameters or string literals as arguments, and it says the column must be text with no converter. Other shapes keep the general advice.

## Tried and ruled out
Re-reading the suggested form with the text reader, then also skipping name.Method(...) calls. Reviewers showed unknown function names, a member of a parameter and a non-text column still passed and failed on the next build.

## Watch out
The text reader checks shape only. Names and column types are known later, by the binder.

In the code: src/Torpor.Generators/Contexts/Queries/Text/UnsupportedConstructs.cs (IsStoppedByForgivingAlone).
