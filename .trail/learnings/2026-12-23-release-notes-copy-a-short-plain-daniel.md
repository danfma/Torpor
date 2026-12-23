---
title: "Release notes copy a short plain migration text or link to the pull request, instead of parsing its Markdown"
author: Daniel
date: 2026-12-23
branch: ci/release-notes
cost: { minutes: 4, tokens: 123979 }
id: l-c9e63541
scope: repo
status: active
src: agent
touches:
  - scripts/lib/release-notes.awk
  - scripts/release-notes.sh
  - cliff.toml
  - ".github/workflows/release.yml"
---

## Decided
The notes copy the breaking section of a pull request body only when it is short plain text. Otherwise they say to see the pull request and the run summary warns. The owner reads the notes before approving the release, and contributors are asked to write a Breaking section, so an odd body needs a warning and a link, not code. The notes are written and uploaded as their own artifact before the solution is restored or built, so what the owner approves is what gets released, and the publishing job runs nothing third-party.

## Tried and ruled out
- Parsing the bodies (rewriting code fences, dropping comments, following lists and code blocks): it grew to 410 lines and six review rounds rejected it, each finding new Markdown corners. A reviewer asking for more parsing is answered by refusing the text instead.
- Skipping internal commit types in git-cliff: skipped commits cannot be counted, so they are kept in an omitted group, and the count is the total minus the listed entries (filtering on "not breaking" silently drops unconventional commits).

## Watch out
- git-cliff's template does not escape commit subjects; the script does.
- The tag pattern must match nothing, or a stable release is split at its pre-release tags.
- git-cliff's output has no final newline, rejects a single ref as a range, and reads the whole history only from HEAD.
- A release body over GitHub's length limit fails only after the packages are pushed.

In the code: scripts/lib/release-notes.awk, scripts/release-notes.sh, cliff.toml, .github/workflows/release.yml (pack job).
