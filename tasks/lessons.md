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
