---
name: land
description: Lands an approved Torpor branch on main - final checks, push, PR, CI, squash-merge, worktree cleanup, trail refresh, resume-point update and the FluxoEscolar notice. Only after the review round approved it.
argument-hint: <worktree> <base> "<PR title>"
disable-model-invocation: true
---

# Land a reviewed branch

Run only when the last review round has no `REPROVADO` and every reservation is either fixed or listed as a follow-up. The owner's standing rule: once reviews pass and CI is green, squash-merge without asking.

## 1. Final checks in the worktree

```sh
cd <worktree>
git status --porcelain                      # must be empty
dotnet csharpier check .                    # the repository's tool, never the global csharpier
dotnet build Torpor.slnx -c Release --no-incremental   # 0 warnings, 0 errors
dotnet test --solution Torpor.slnx -c Release --no-build
trail build --no-gitignore --no-ignore && trail check --base <base>
```

Any failure stops the flow: fix it (a small commit, staged by name, never `git add -A`) and, if it changed code, get one reviewer to look at that commit.

## 2. Push and open the PR

- `git fetch origin`; if `origin/main` moved past `<base>`, the PR will need `gh pr update-branch` (never a force push).
- `git push -u origin <branch>`.
- Write the body to the scratchpad and pass it with `--body-file`:
  - **Summary**: what the change does, in the ADR's terms;
  - **Breaking changes**: API and behaviour;
  - **Verification**: build, tests (totals), the AOT hook result, the review rounds and final verdicts;
  - **Known limits and follow-ups**: every recorded reservation, the benchmark deltas with the method (local A/B, not cloud);
  - end with the attribution line required by the session.
- `gh pr create --base main --head <branch> --title "<conventional title>" --body-file <file>`.

## 3. CI and merge

- Wait for checks in the background: `gh pr checks <n> --watch --interval 30`, then read the result.
- If behind: `gh pr update-branch <n>` and wait again. A red check: read the log (`gh run view --log-failed`), fix, push, wait.
- Green and `mergeStateStatus` CLEAN: `gh pr merge <n> --squash --delete-branch`.
- `git switch main && git pull --ff-only` in the main checkout; note the merge commit.

## 4. Clean up

- `git worktree remove <worktree>` (it may already be gone after `--delete-branch`), `git worktree prune`.
- Remove only finished worktrees; leave the FluxoEscolar pins (`../Torpor-pin-fluxoescolar*`) and any worktree of a PR that waits for the owner.
- `trail build --no-gitignore --no-ignore` in the main checkout.

## 5. Record and notify

- Update the memory `resume-point.md` (main commit, what merged, open follow-ups, the queue) and its line in `MEMORY.md`.
- If the change is something FluxoEscolar waits for (see `fluxoescolar-requirements.md`, re-evaluation triggers), list agents first and send the `edugo` session a direct message in pt-BR: the commit, what changes for them, breaking changes, known limits. It is information only; do not ask them to act.
- Tell the user in pt-BR: PR number, merge commit, CI result, follow-ups, what was cleaned up.
