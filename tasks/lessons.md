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

## 2026-12-03: A mutation test that never mutated

**What happened:** I checked a new test by mutating the fix with `sed`. csharpier had split the
line, so `sed` matched nothing, the code stayed intact, and the test "passed against the
mutation". That looked like a weak test, but no mutation had happened.

**Rule:** when mutating code to validate a test, assert that the mutation applied before
trusting the result. Use a script that fails if nothing changed, e.g. Python
`assert new != old`, or `git diff --stat` on the file. A plain `sed` returns 0 even when it
matches nothing.

## 2026-12-04: A mutation that did not compile, tested against stale binaries

**What happened:** a mutation of the failure classifier broke the nullable flow analysis
(CS8602), so the build failed. The script ran the tests anyway with `--no-build`, against the
binaries of the previous mutation. One suite showed 0 failures and the other showed the previous
mutation's failures, which looked like a real result.

**Rule:** a mutation check must assert that the mutated build succeeded (0 errors) before running
any test, and rebuild after restoring. Asserting that the text changed is not enough.

## 2026-12-04: a NuGet packaging claim needs a probe of the consumer, not of the nuspec

I confirmed a reviewer's claim that `exclude="Build,Analyzers"` keeps Torpor's generator away from
`Torpor.Npgsql` consumers by reading the nuspec. A probe with local packages showed the opposite on
SDK 11.0.100: the analyzer and the `buildTransitive` targets reached both an adapter-only project
and an `App → ProjectReference → PackageReference` chain.

**Rule:** before calling a packaging or asset-flow claim real, build a throwaway consumer from
locally packed packages and check what it actually imports. The nuspec only shows what was
declared.
