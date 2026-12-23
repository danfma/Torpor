---
title: "Release notes copy a short plain migration text or link to the pull request, instead of parsing its Markdown"
author: Daniel
date: 2026-12-23
branch: ci/release-notes
cost: { minutes: 2, tokens: 19905 }
id: l-c9e63541
scope: repo
status: active
src: agent
touches:
  - ".github/workflows/ci.yml"
  - CONTRIBUTING.md
  - docs/releasing.md
  - scripts/release-notes.sh
  - scripts/test-release-notes.sh
  - scripts/lib/breaking-text.awk
  - cliff.toml
---

## Decided
A breaking section is copied only when short and plain; otherwise the notes point to the pull request and the run warns. The owner reads the notes before approving, so odd text needs a warning and a link, not code.

## Tried and ruled out
- Parsing the bodies: it grew to 410 lines and six review rounds rejected it, each with new Markdown corners. Answer a request for more parsing by refusing the text.
- Skipping internal commit types in git-cliff: skipped commits cannot be counted.

## Watch out
- git-cliff's template does not escape commit subjects.
- Its tag pattern must match nothing, or a stable release is split at pre-release tags.
- A too long release body fails only after the packages are pushed.

In the code: scripts/lib/breaking-text.awk, scripts/release-notes.sh, cliff.toml.
