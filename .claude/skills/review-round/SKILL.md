---
name: review-round
description: Runs one review round of a Torpor change with the three Claude reviewers (backend-reviewer, architecture-reviewer, blind-reviewer) in parallel, consolidates their verdicts, and writes the numbered fix brief for the implementer. Use at every checkpoint of a branch before a PR, after each fix round, or when the user says "rode a revisão", "review round", "rodada de revisão", "revise o range".
argument-hint: <worktree> <base>[..<head>] [goal] [--focus <from>..<head>]
---

# Review round

One round = three independent Claude reviews of a commit range, one consolidated verdict, one fix brief. Reviews are done by Claude subagents only (never agy, opencode or another external agent).

## Inputs

- **Worktree**: absolute path of the checkout under review.
- **Range**: `<base>..HEAD` (the whole change) and, from round 2 on, a **focus** range of the new fix commits (`<last reviewed head>..HEAD`).
- **Goal**: one paragraph of what the change must do (ADR number, the user-visible behaviour). The blind reviewer never gets it.
- **Previous findings** (round 2+): the list the fix round claimed to close.

Before launching, verify cheaply with git: `git -C <worktree> log --oneline <range>`, `git -C <worktree> status --porcelain` (must be clean). Never review an uncommitted tree.

## Launch the three reviewers in one message, in parallel, in the background

Every brief must contain this trail rule verbatim:

> Run `trail build --no-gitignore --no-ignore` in the worktree first (graft/ is already excluded); then trail ask/grep/skeleton/callers before grep or reading whole files. Never pipe trail output through head/tail/sed. Read-only: do not edit, commit or change files (dotnet build/test is fine for evidence).

1. **backend-reviewer**: the worktree, the range and focus, the goal, the previous findings to verify one by one ("verify in code, do not trust the claim"), the hot paths that must not regress (name them), and `~/.claude/rules/backend.md`. Ask for the verdict and findings with file:line, severity and a concrete fix.
2. **architecture-reviewer**: the same, plus dependency direction (for example `src/Torpor/Sql` imports no upper layer), cohesion, namespace/folder semantics and **ADR text vs code agreement**.
3. **blind-reviewer**: ONLY the worktree path, the full range `<base>..HEAD` and the trail rule. No goal, no history, no findings.

Do not override the agents' models. Do not also review the same files yourself while they run.

## Consolidate

When all three report:

- Table: reviewer · verdict (`APROVADO` / `APROVADO COM RESSALVAS` / `REPROVADO`) · blocking findings.
- `REPROVADO` from any reviewer blocks the merge. A finding two reviewers found independently is confirmed.
- For each finding decide: **fix now**, **fix cheaply myself** (docs, member order, a one-line guard), or **record as a PR follow-up** (with the reason). Never drop a finding silently; report the `APROVADO COM RESSALVAS` items to the user.
- A design choice between options is yours to make and state; an API name or a public redesign waits for the owner.

## Fix brief (when anything is fixed by the implementer)

Write it to the scratchpad and send it to the same implementer agent (SendMessage), numbered, blocking items first:

- each item: the problem with file:line, the reviewer(s) who found it, the fix to apply, and the test that must fail before the fix (red first) and pass after;
- the standing rules: new commits on top (no history rewrite), through the pre-commit AOT hook, `dotnet csharpier check .`, Release build with 0 warnings, `dotnet test --solution` green, `trail check --base <base>`, never `git add -A` at the root, the trail rule above;
- benchmarks only if the round touches a hot path: delegate to the `bench-ab` agent (local interleaved A/B, never the cloud script);
- the report: rename `REPORT.md` to `REPORT-r<N>.md` and write a new `REPORT.md` item by item with the verification lines.

## Tell the user

In pt-BR, short: the three verdicts, what blocks, what you decided and why, and what happens next (fix round N+1 or the `/land` flow).
