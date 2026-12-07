# Phase 5 step A — ADR-0011

Scope: documentation only, in `criteria-queries`; no implementation, plan edits, push or PR.

- [x] Read the journey, lessons, prerequisite ADRs and mandatory backend rules.
- [x] Validate mapping emission, converters, query execution, SQL syntax and sample contracts.
- [x] Write Proposed ADR-0011 with numbered decisions, deviations, tests and open questions.
- [x] Review all seven task requirements and the documentation diff.

## Review

ADR-0011 remains Proposed. It specifies typed metadata, column-local conversion, immutable
criteria, tracked/staged execution, public AST changes, TORP0038, exclusions, acceptance tests,
the Where-term mutation and the paged Ordering sample. No implementation or plan files changed.

Documentation diff check: `git diff --cached --check`, exit 0. Final build, test, format, pack
and AOT commands are explicitly skipped for this ADR-only task. The ordinary pre-commit hook
must not be bypassed; its inspected path skips documentation-only staged files.

The first commit attempt failed because `.husky/_/husky.sh` was absent. Recovery used the
repository's existing `dotnet husky install` tool (exit 0); only ignored local hook bootstrap
files were generated, and `core.hooksPath` remained `.husky`. Retry the same commit with hooks on.

Finalization evidence (commit, actual hook outcome, final git status, omissions and printed report)
is recorded in `/Volumes/Work/tmp/oc-logs/phase5-adr.REPORT.md`, outside the repository as required.
