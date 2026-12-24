---
title: A diagnostic with two wordings keeps one descriptor and varies a placeholder
author: Agent
date: 2026-12-24
branch: feat/sql-fragments
cost: { minutes: 1, tokens: 1392 }
id: l-f274a85e
scope: repo
status: active
src: agent
touches:
  - src/Torpor.Generators/Contexts/ContextDiagnostics.cs
  - tests/Torpor.Generators.Tests/Docs/DiagnosticsReferenceTests.cs
  - docs/guide/diagnostics-reference.md
---

## Decided
A diagnostic that needs a second wording keeps one descriptor and puts the differing tail in a message placeholder, because the reference-page test compares the declared descriptors with the released ids one to one, so a second descriptor with the same id would fail it.

## Tried and ruled out
A second descriptor with the same id for the SQL-text wording: ruled out because that test lists every declared descriptor id (found by reading it, not by running it).

## Watch out
The page then quotes the placeholder, so its Cause section has to spell out each ending, otherwise a reader cannot find the message they saw.

In the code: src/Torpor.Generators/Contexts/ContextDiagnostics.cs (TORP0088), tests/Torpor.Generators.Tests/Docs/DiagnosticsReferenceTests.cs (TheReleasedRulesAreTheDeclaredDescriptors), docs/guide/diagnostics-reference.md.
