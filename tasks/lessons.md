# Lessons

## 2026-12-03 — Release failed: `gh api` error body parsed as data

**What happened:** the `Create tag` step captured `gh api .../git/ref/tags/vX --jq .object.sha || true`.
On 404, `gh api` prints the JSON error body to **stdout** (ignoring `--jq`) and exits 1; `|| true`
hid the exit code, so the error body was treated as an existing tag SHA and the release stopped.
Nothing was published. Two reviewers and local tests missed it because the step only ran in CI.

**Rules:**
- Branch on the **exit status** of CLI calls (`if out="$(cmd)"; then`), never on whether stdout is
  empty. Never combine `|| true` with captured output.
- Before shipping a workflow step that calls an external CLI/API, run its error path (404, auth
  failure) locally against the real service, not just the happy path.
- Steps that only run in a release workflow deserve a local dry-run of each branch before the first
  real dispatch.

## 2026-12-03 — Opened PRs the owner did not need

**What happened:** after Phase 2 passed the review agents, I opened PR #8 and the docs PR #9 and
merged them as soon as CI was green. The owner does not want PRs opened for this. Our review
agents plus a blind `agy` review give the second opinion. PR #8 merged before Copilot could
review it, so the PR added no review value.

**Rules:**
- Review with backend-reviewer and architecture-reviewer, plus `agy` blind when a different
  opinion helps (pass only the repo path and commit range). Do not open PRs to get reviews.
- `main` is protected (PR required, enforced for admins), so landing on `main` still needs a
  PR. Use it only as the merge vehicle, and confirm with the owner how to land.
- `agy` print mode: put flags before `-p` (`agy --mode plan --effort high -p "..."`).
  Otherwise `-p` takes the next flag as its prompt.
