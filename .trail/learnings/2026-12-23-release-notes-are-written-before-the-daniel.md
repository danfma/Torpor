---
title: "Release notes are written before the release is approved, and grouping leaves three traps in git-cliff"
author: Daniel
date: 2026-12-23
branch: ci/release-notes
cost: { minutes: 7, tokens: 164879 }
id: l-618925d7
scope: repo
status: active
src: agent
touches:
  - ".github/workflows/ci.yml"
  - ".github/workflows/release.yml"
  - CONTRIBUTING.md
  - cliff.toml
  - docs/releasing.md
  - scripts/install-git-cliff.sh
  - scripts/lib/release-notes.awk
  - scripts/release-notes.sh
  - scripts/test-release-notes.sh
---

## Decided
The notes are written and uploaded as their own artifact before the build restores or runs anything, so what the owner reads before approving is what gets released, and the publishing job runs nothing third-party. A separate artifact keeps the file out of the packages that are pushed and attached.

## Tried and ruled out
- Skipping internal commit types in git-cliff: skipped commits cannot be counted, so they are kept in an omitted group.
- Filtering that group in the template to count it: filtering on "breaking = false" silently drops unconventional commits. The count is the total minus the listed entries.
- Letting git-cliff see the tags: a stable release spans several pre-release tags and would be split, so the tag pattern is set to match nothing and the script picks the range.

## Watch out
- git-cliff's output has no final newline, so a plain shell read loop drops its last line.
- git-cliff rejects a single ref as a range: the whole history is read from HEAD only.
- A release body over GitHub's length limit fails only after the packages are pushed, so long migration texts are dropped beforehand.

In the code: cliff.toml, scripts/release-notes.sh, .github/workflows/release.yml (pack job).
