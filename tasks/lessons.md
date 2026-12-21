# Lessons

## 2026-12-21 — Size cloud test sandboxes at medium and reuse across rounds

Creating and deleting throwaway `large` (8 vCPU / 16 GiB) sandboxes for every
`scripts/test-cloud.sh` run paid ~1-2 min of cold apt/.NET bootstrap for ~1 min of tests and
risked wasting compute when left running between rounds.

**Rules:**
- Default `scripts/test-cloud.sh` to `--size medium` (4 vCPU / 8 GiB); keep
  `scripts/run-benchmarks-cloud.sh`'s script default at `medium`, and pass `--size large`
  explicitly as our operational choice for benchmarks (never mix sizes or compare across sandboxes).
- Pass `--reuse NAME` across consecutive test rounds so the sandbox suspends (`sbx --cloud stop`)
  between runs, preserves SDK/NuGet/Docker images under the same ID, and skips redundant installs.
- Remove the reusable sandbox (`sbx --cloud rm --force NAME`) once the wave or task is finished.

## 2026-12-07 — Validate the dependency actually resolved, and memoize only success

The third Phase 6 review found that snapshotting resolver descriptors protected validation but not
resolution: a singleton registered after AddTorpor still won GetService<ITenantResolver>(). The
per-provider Lazy also retained a failed capability probe indefinitely.

**Rules:** pin the selected validated scoped registration under a Torpor-owned private key and
resolve that key, not a public last-registration-wins slot; refuse the scope when the public slot
no longer yields that owned instance (fail closed, never silently ignore). Test a scoped registration before
AddTorpor followed by a singleton after it, for both factory and implementation-type descriptors.
Keep validation free of scoped construction. Memoize only successful provider builds; serialize
first use when the contract promises a single successful concurrent probe. Test fail-then-recover
with the same provider instance, and retain the concurrent single-probe regression. Document
fail-closed non-Persist membership and the O(entries), unmeasured stream/flush scans explicitly.

## 2026-12-07 — Tenant membership checks must not become cascade admission

An ownership preflight admitted untracked collection members before checking whether the bag was
modified and before validating back-references. A second flush then resurrected an explicitly deleted
child retained in an unchanged bag; removing a child after failed validation still left its insert pending.

**Rules:** keep collection admission exclusively in modified-bag Persist, after every back-reference
in that bag passes. Verification never fills ownership. Cover successive flushes and remove-after-failure
in both sync and async fake-database tests, not just first-flush SQL. Specialize membership verification
away for global child trackers. Keep pending-write lookahead pure and name the stream ownership scan
explicitly. Snapshot DI descriptors at registration rather than closing over a mutable service collection.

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

## 2026-12-05: a benchmark comparison whose baseline changed with the code under test

**What happened:** to judge Phase 3's hydration contract, I compared `main` and the branch by
their ratio to hand-written rows in the same run. But I had rewritten the hand-written code on the
branch only, and the tracker replicas did different work. I also reran Native AOT only after an
unfavourable result, and pooled two rows into one range. A blind review rejected the conclusions,
and the measurement was redone with one harness.

**Rules:**
- When comparing two commits, the baseline rows must be the same code on both sides. Run the old
  commit with the new harness, change only what its API forces, and list each difference.
- Decide the number of runs before looking at results, and report every run, per row. Never
  rerun one side because a result looks wrong.
- Before calling a difference noise, measure the noise. Identical code still moves its ratio
  between sandboxes (up to 3 to 5 points here).

## 2026-12-05: "csharpier clean" read from the wrong line

**What happened:** I reported csharpier clean after reading only the last line of
`dotnet csharpier check .` (the file count). The "Was not formatted" errors were printed above it.
The file list I gave to `format` came from condensed `git status` output, so it was incomplete.

**Rule:** judge a check by its exit code (`cmd >/dev/null 2>&1; echo $?`), never by a tail of its
output. Build file lists with `git ls-files` or `git diff --name-only`, not from tool output
meant for reading.
