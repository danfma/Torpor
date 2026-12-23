---
title: "Release notes are written before approval, and PR text is rewritten rather than filtered"
author: Daniel
date: 2026-12-23
branch: ci/release-notes
cost: { minutes: 7, tokens: 59149 }
id: l-9f58318c
scope: repo
status: active
replaces: l-618925d7
src: agent
touches:
  - cliff.toml
  - docs/releasing.md
  - scripts/lib/release-notes.awk
  - scripts/release-notes.sh
  - scripts/test-release-notes.sh
  - ".github/workflows/release.yml"
---

## Decided
The notes are written and uploaded as their own artifact before the solution is restored or built, so what the owner reads before approving is what gets released; the .NET tools used for the version have already run by then. The publishing job runs nothing third-party. PR bodies are untrusted: the extractor writes every code fence itself and defuses any other line that would open one, so what it treats as code is code in the output.

## Tried and ruled out
- Passing fences through and only tracking their state: each Markdown corner (fence on a list marker, after a comment, in a quote) let raw HTML or unrelated PR sections into the notes, over two review rounds.
- Skipping internal commit types in git-cliff: skipped commits cannot be counted, so they are kept in an omitted group.
- Filtering that group in the template to count it: filtering on "breaking = false" silently drops unconventional commits. The count is the total minus the listed entries.

## Watch out
- The tag pattern must match nothing, or a stable release is split at its pre-release tags.
- git-cliff's output has no final newline, and it rejects a single ref as a range.
- A release body over GitHub's length limit fails only after the packages are pushed.

In the code: cliff.toml, scripts/release-notes.sh, scripts/lib/release-notes.awk, .github/workflows/release.yml (pack job).
