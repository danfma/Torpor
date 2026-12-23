# Releasing Torpor

Packages are published to nuget.org from GitHub Actions using
[Trusted Publishing](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing)
(OIDC → short-lived API key). No long-lived NuGet API key is stored anywhere.

## One-time setup

1. **GitHub repository.** Create `https://github.com/danfma/Torpor` and push `main`.
   Prefer a **public** repository: for private repositories nuget.org activates the policy only
   temporarily (7 days) until the first successful publish.
2. **nuget.org account.** Sign in as `danfma` and make sure two-factor authentication is enabled.
3. **Trusted Publishing policy.** On nuget.org: *username → Trusted Publishing → Add policy*:
   - Policy owner: `danfma`
   - Repository Owner: `danfma`
   - Repository: `Torpor`
   - Workflow File: `release.yml` (file name only)
   - Environment: `release`
   - Scope: allow **pushing new packages** (the first `Torpor` push creates the ID) and new versions,
     package glob `Torpor*`.
4. **GitHub environment and secret.** In the repository settings create the environment `release`:
   - **Required reviewers** — every push to nuget.org is permanent.
   - **Deployment branches and tags: Selected → `main`** — the Trusted Publishing policy binds the
     workflow file and environment but not the branch; this is the real branch barrier (the
     `if: github.ref == 'refs/heads/main'` in the workflow can be removed by anyone who edits it on
     another branch).
   - Environment secret `NUGET_USER` = `danfma` (nuget.org profile name, **not** the e-mail).
5. **Branch protection on `main`.** Require pull requests and the `CI` check; allow **squash merge
   only**, with the default commit message set to the **PR title**. CI validates the title (also
   when it is edited), and that title becomes the commit GitVersion reads.
6. **Local git hooks.** Any `dotnet restore`/`build` outside CI runs `dotnet tool restore` and
   `dotnet husky install` once per working tree, enabling the hooks in `.husky/`. Set
   `HUSKY=0` to skip it.

## Commit convention

The version is calculated from commit messages, so every commit on `main` must follow
[Conventional Commits](https://www.conventionalcommits.org/):
`<type>[(scope)][!]: <description>`, with type one of
`build chore ci docs feat fix perf refactor revert style test`.
`scripts/check-commit-message.sh` enforces it locally (commit-msg hook) and on pull requests (CI
checks the PR title).

Because `main` only receives squash commits whose message is the PR title, **everything that drives
the version must be in the PR title**: mark breaking changes with `!` (`feat(session)!: ...`), not
only with a `BREAKING CHANGE:` footer, and put `+semver: major` in the title to release `1.0.0`
(the footer and body forms work only for commits pushed to `main` as-is). `scripts/test-versioning.sh` runs in CI and verifies that
the hook and `GitVersion.yml` agree, together with the release guards below.

## How the version is calculated

[GitVersion](https://gitversion.net/) 7 (`GitVersion.yml`), in three steps:

1. **Base version** — the latest `v*` tag reachable from `main`; before any tag, `next-version`
   (`0.1.0`).
2. **Increment** — the **highest** bump among all commit messages since that tag, applied once:

   | Commit message | Bump while on 0.x |
   |---|---|
   | `fix:` / `perf:` | patch |
   | `feat:` | minor |
   | `type!:` or a `BREAKING CHANGE:` footer | minor (0.x convention) |
   | `+semver: major` in the body | major — the only way to release `1.0.0` |
   | anything else (`chore:`, `docs:` …) | patch (branch default, so a release is never lower than the last tag) |

   While the base tag is an unreleased pre-release (e.g. `0.1.0-alpha.2`), the core version does not
   move; only the pre-release counter advances.
3. **Label and counter** — the workflow's `channel` input sets the label (`alpha`, `beta`, `rc`);
   `stable` drops the suffix. The counter is "existing tags with the same core and label + 1".

Examples from `v0.1.0`: `fix:` → `0.1.1-alpha.1`; `feat:` → `0.2.0-alpha.1`; channel `stable`
right after `v0.1.0-alpha.3` → `0.1.0`.

Channels never go backwards for the same core version: after `v0.2.0-beta.1`, `alpha` for `0.2.0`
is rejected (order: `alpha < beta < rc < stable`).

To preview locally: `scripts/release-version.sh alpha` (or `beta`, `rc`, `stable`).

When 1.0.0 ships, change `major-version-bump-message` in `GitVersion.yml` to also match `!` and
`BREAKING CHANGE:` so breaking changes bump the major version.

## Publishing a version

1. GitHub → **Actions → Release → Run workflow**, branch `main`, choose the `channel`.
2. Job **pack** (read-only token, no persisted credentials): `scripts/release-version.sh` calculates
   the version and applies the guards, then format check, build and pack with
   `-p:Version=<version>`. Before the build it writes the [release notes](#release-notes) and shows
   them in the job summary. It fails when:
   - `v<version>` already exists on another commit;
   - the channel would go backwards (see above);
   - `v<version>` is on this commit **and** its GitHub release exists (already released).
3. Read the release notes in the run summary, then approve the `release` environment.
4. Job **publish** (no checkout, no build): creates the `v<version>` tag through the API **first**
   (a tag is reversible, a nuget.org push is not), exchanges the OIDC token for a temporary API key,
   pushes `.nupkg` + `.snupkg`, then creates the GitHub release with the notes from **pack**
   (pre-release unless `stable`).

**Partial failures.** If a run stops after creating the tag, run the workflow again (or "Re-run
failed jobs"): the tag on the same commit is detected as a resume, the version is the same, and the
push uses `--skip-duplicate`. If new commits landed on `main` meanwhile, the run is refused because
the tag points to another commit — finish it with "Re-run failed jobs" on the original run, or
delete the dangling tag if the package was never pushed.

If such a tag is left without a release and a later version is released instead, the later notes
start at that tag. Before approving, write them from the last published release with
`scripts/release-notes.sh <from-tag> <to-ref> <version>`, and edit the release afterwards.

**Concurrency.** Runs share the `release` group: one runs, one waits; a third dispatch replaces the
waiting one.

> nuget.org does not allow deleting packages, only unlisting. Preview the version locally before
> running the workflow.

## Release notes

`scripts/release-notes.sh` writes them with [git-cliff](https://git-cliff.org/) (`cliff.toml`,
pinned in `scripts/install-git-cliff.sh`, offline) from the squash commit subjects, which are the PR
titles.

- **Groups:** breaking changes, features, fixes, performance, documentation. `docs(adr)`,
  `perf(benchmarks)`, `build`, `ci`, `chore`, `test`, `refactor`, `style`, `revert` and
  unconventional subjects are only counted, unless they are breaking. A revert raises a warning in
  the run summary, because what it undid may still be listed.
- **Migration:** under each breaking change comes what its PR body says under a heading that starts
  with `Breaking` (`## Breaking`, `## Breaking Change`), up to the next heading of the same or a
  higher level, or, without one, the paragraph that starts with `**Breaking:**`. The text is copied
  as it is, and only that: a list or code that follows the paragraph is left out without a warning,
  and a `BREAKING CHANGE:` line in the body is not read.
  - It is not copied, and the notes say to see the pull request, when it has:
    - a second `Breaking` section, or, in a section, a heading, underlined ones included;
    - a code fence, an HTML tag or comment, or an `@mention` (tags and mentions inside a code span
      are fine);
    - a backtick that is escaped, doubled or not paired on its line;
    - more than 1,500 bytes;
    - as a paragraph, a final colon or a second `**Breaking:**` paragraph.
  - The run summary warns about a text that was not copied and about a breaking PR with none.
  - A `## Breaking` line inside a code block or comment of the body is taken for the heading, so
    read the text before approving.
- **Range:** a pre-release starts at the last `v*` tag, a stable release at the last stable tag (the
  whole history if there is none). Promoting a commit that already has a tag (`beta` right after
  `alpha`, with nothing new) therefore lists no changes.
- **Fixing the text:** edit the PR body and run the workflow again. A subject cannot be edited after
  the merge, so edit the published release instead. After a failure in **publish**, "Re-run failed
  jobs" keeps the notes that were approved; re-running **pack** writes them again.
- **Length:** a GitHub release holds 125,000 characters. **pack** fails above 120,000 bytes.

To preview, with `gh` signed in and git-cliff on the `PATH` (the installer is for Linux only; on
macOS, `brew install git-cliff`):

```sh
scripts/install-git-cliff.sh ~/.local/bin
scripts/release-notes.sh 0.1.0-alpha.6                              # HEAD as that version
scripts/release-notes.sh v0.1.0-alpha.4 v0.1.0-alpha.5 0.1.0-alpha.5  # a published range
```

## Requesting the `Torpor.*` ID prefix reservation

Do this **after** `Torpor` is published and validated on nuget.org.

Send an e-mail to **account@nuget.org**:

> **Subject:** ID prefix reservation request: `Torpor.*`
>
> Hello,
>
> I would like to reserve the package ID prefix `Torpor.*` for the nuget.org owner **danfma**.
>
> - Existing package: https://www.nuget.org/packages/Torpor
> - Project: Torpor ORM, an MIT-licensed, Native AOT-first ORM for .NET —
>   https://github.com/danfma/Torpor
> - Planned packages under the prefix: `Torpor.Npgsql`, `Torpor.SqlClient`,
>   `Torpor.Sqlite`.
> - All packages are published from the repository above via Trusted Publishing, with consistent
>   authorship (`danfma`) and an MIT license expression.
>
> Thank you.

Reviewers check, among other criteria, whether the prefix clearly identifies the owner and whether
packages have consistent authorship and a license expression. Because the owner is a personal
account whose name differs from the prefix, they may ask for additional proof of identity or reject
the request; moving the packages to a nuget.org organization named `Torpor` makes a stronger case.
