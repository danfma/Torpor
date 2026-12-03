# Bootstrap: Torpor specification + NuGet prefix reservation

Extract the architectural specification agreed in the Gemini conversation into a versioned
document (`docs/specification.md`, English) and prepare the minimum repository setup needed to
publish a first, legitimate `Torpor` package (`0.1.0-alpha.1`) via GitHub Actions Trusted
Publishing and then request the `Torpor.*` ID prefix reservation on nuget.org.

Out of scope: any ORM implementation beyond a minimal real public surface; publishing or pushing
anything (the user does it); other packages (`Torpor.Domain`, `Torpor.Npgsql`, ...).

## Decisions (confirmed with the user on 2026-12-03)

| Topic | Decision |
|---|---|
| License | MIT |
| Target frameworks | `net10.0;net11.0` (net10 is the hard floor: generic `[UnsafeAccessor]` and `[UnsafeAccessorType]`) |
| First package | Only `Torpor`, with a small but real public API — no empty placeholder (squatting risk) |
| Language | English for spec and README |
| Repository / author | `https://github.com/danfma/Torpor`, author `danfma` |
| nuget.org owner | Personal account `danfma` (an org named `Torpor` was recommended for a stronger prefix request; declined for now) |
| Publishing | GitHub Actions + Trusted Publishing (`NuGet/login`), manual `workflow_dispatch` (superseded the tag trigger in Phase 4) |
| Versioning | GitVersion 7.0.1 from Conventional Commits; channel input alpha/beta/rc/stable (Phase 4) |
| First version | `0.1.0-alpha.1` |

## For Future Agents
As work proceeds: mark checkboxes `- [x]` as items complete; when a phase is done,
set its status to `Complete` and write its **Phase Summary** (what was done, key
decisions, anything needed to continue with zero context); run the phase's
**Verification Plan** and record the result before moving on. When all phases are
done, fill in **Final Recap** and **Deployment Plan**.

## Phase 1: Specification document
Status: Complete

- [x] Write `docs/specification.md` (English) with sections 1–6 of the Gemini spec v1.0, renamed to Torpor
- [x] Add the package layout table (`Torpor`, `Torpor.Domain`, `Torpor.Npgsql`, `Torpor.SqlServer`, `Torpor.Sqlite`)
- [x] Add "Technical risks and open questions" (items found while reviewing the spec)
- [x] Keep the roadmap backlog (batching/ID generation, concurrency/transactions, mapping DSL)

### Verification Plan
- `grep -c '^## ' docs/specification.md` → at least 8 top-level sections
- `grep -ci 'nhibernate next' docs/specification.md` → only in the "origin" note, product named Torpor everywhere else

### Phase Summary
`docs/specification.md` written in English: sections 1–5 of the Gemini spec v1.0 (renamed to
Torpor), §6 package layout with a "Depends on" column and explicit dependency direction, §7 with 12
technical risks/open questions (cross-assembly `LazyRef<T>`, "syntax-only" being too strict,
per-compilation interceptors, generator chaining, `DbBatch` per provider, provider-dependent zero
boxing, L2 snapshot versioning, `readonly` field mutation, multi-target cost, name collision,
adapter naming dialect vs driver, converter placement), §8 roadmap backlog.
Verification: 8 `##` sections; "NHibernate Next" only on line 5 (origin note).

## Phase 2: Repository and package scaffolding
Status: Complete

- [x] `git init` with `main` as default branch; `.gitignore` (dotnet) and `.editorconfig`
- [x] `global.json` pinning SDK `11.0.100` (`rollForward: latestFeature`) — required to build `net11.0`
- [x] `Directory.Build.props` with shared build settings (Nullable, warnings as errors, deterministic, AOT/trim analyzers) and shared package metadata (Authors, MIT, repo URL, readme, tags, symbols)
- [x] `src/Torpor/Torpor.csproj` targeting `net10.0;net11.0`, `IsAotCompatible=true`, `IsPackable=true`, version `0.1.0-alpha.1`
- [x] Minimal real public API: `IAotValueConverter<TDomain, TProvider>` (static abstract converter, spec §3)
- [x] Add project to `Torpor.slnx`
- [x] `LICENSE` (MIT, 2026, danfma) and `README.md` (title "Torpor ORM", pre-alpha status, link to spec) packed into the nupkg

### Verification Plan
- `dotnet build -c Release` → 0 warnings, 0 errors, both TFMs
- `dotnet pack -c Release -o artifacts` → `artifacts/Torpor.0.1.0-alpha.1.nupkg` and `.snupkg`
- `unzip -l artifacts/Torpor.0.1.0-alpha.1.nupkg` → contains `lib/net10.0/Torpor.dll`, `lib/net11.0/Torpor.dll`, `README.md`, no `LICENSE` file needed (license expression)
- nuspec inside the nupkg has `<license type="expression">MIT</license>`, `<readme>`, `<repository type="git" url=... commit=...>`
- `dotnet csharpier check .` → clean

### Phase Summary
Repo initialised (`git init -b main`, no commits yet). `global.json` pins SDK 11.0.100;
`Directory.Build.props` holds build + package metadata (packable only when a project opts in);
`src/Torpor` targets `net10.0;net11.0`, `IsAotCompatible`, version `0.1.0-alpha.1`, with a single
public type `Torpor.Conversion.IAotValueConverter<TDomain, TProvider>`.
Verification: build 0 warnings/0 errors; pack produced `Torpor.0.1.0-alpha.1.nupkg` + `.snupkg`
with `lib/net10.0`, `lib/net11.0`, README, `<license type="expression">MIT</license>`,
`<repository>`; csharpier clean. The local nupkg has no commit in `<repository>` (no commits yet):
do NOT publish it by hand — publish only through `release.yml`.
Reviews: backend-reviewer and architecture-reviewer both "APROVADO COM RESSALVAS"; applied:
tag-on-main check, `--skip-duplicate`, `NuGet/login` pinned by SHA (v1.2.0), required reviewers on
the `release` environment, spec §6 dependency column, risks 11–12, converter placement remark.
Rejected: "Trusted Publishing has no scope/glob fields" — the official doc has a "Select Scopes"
section with a glob pattern.

## Phase 3: Release workflow (Trusted Publishing)
Status: Complete

- [x] `.github/workflows/ci.yml`: build + pack on push/PR to `main`
- [x] `.github/workflows/release.yml`: on tag `v*`, verify tag == project version, pack, `NuGet/login@v1` (`id-token: write`, `user: ${{ secrets.NUGET_USER }}`), `dotnet nuget push`, environment `release`
- [x] Document the manual steps in `docs/releasing.md` (GitHub repo, nuget.org policy, secret, tag, prefix e-mail)

### Verification Plan
- `python3 -c "import yaml,sys;[yaml.safe_load(open(f)) for f in sys.argv[1:]]" .github/workflows/*.yml` → no error
- `grep -n 'id-token: write' .github/workflows/release.yml` → present at job level
- If `actionlint` is installed: `actionlint` → clean

### Phase Summary
`ci.yml` (format check, build, pack on push/PR to `main`) and `release.yml` (tag `v*` → commit
must be on `main` → tag must equal `PackageVersion` → pack → `NuGet/login` OIDC → push with
`--skip-duplicate`; `id-token: write` only on the job; environment `release`).
`docs/releasing.md` documents the one-time setup, the release procedure and the prefix e-mail.
Verification: `actionlint` clean; `dotnet msbuild -getProperty:PackageVersion` → `0.1.0-alpha.1`.

## Phase 4: Automatic versioning with manual release trigger
Status: Complete

- [x] Validate GitVersion 7.0.1 behaviour in scratch repos (ManualDeployment, increment Patch, 0.x breaking → minor, `(?m)` footer, label override)
- [x] `GitVersion.yml` (tag-prefix `v`, Conventional Commits regexes, scope class shared with the hook)
- [x] `scripts/check-commit-message.sh` + `.husky/commit-msg`; `InstallGitHooks` MSBuild target (once per clone, never in CI, never fails the build)
- [x] `scripts/release-version.sh` (version + guards: tag on another commit, channel regression, unknown labels, resume)
- [x] `scripts/test-versioning.sh` (25 cases, mutation-tested) running in CI
- [x] `release.yml` rewritten: `workflow_dispatch` → `pack` (read-only) → `publish` (no checkout; tag via API before push; `--skip-duplicate` only on resume; GitHub release)
- [x] `ci.yml`: PR title check (incl. `edited`), versioning tests, version preview; actions pinned by SHA
- [x] Version removed from csproj (`0.0.0-dev` local fallback; CI passes `-p:Version`)
- [x] `docs/releasing.md` updated (commit convention, calculation, guards, partial failures, environment branch rule, squash-by-title)
- [x] nuget.org Trusted Publishing policy "Torpor packages" created via browser

### Verification Plan
- `scripts/test-versioning.sh` → "All versioning tests passed"
- `dotnet build Torpor.slnx -c Release` → 0/0; `dotnet pack ... -p:Version=0.1.0-alpha.1` → nupkg + snupkg
- `dotnet csharpier check .` and `actionlint` → clean
- `git commit --allow-empty -m "Update readme"` → rejected by the hook

### Phase Summary
All verifications passed (2026-12-03). Reviews: architecture-reviewer REPROVADO in round 1
(idempotency, channel regression, scope mismatch, least privilege, squash) → all fixed → round 2
APROVADO COM RESSALVAS; backend-reviewer APROVADO COM RESSALVAS (both rounds). Ressalvas applied:
`edited` PR trigger, `--skip-duplicate` only on resume, single-TFM hook condition, unknown-label
message, explicit `Torpor.slnx`. Ressalvas left open: GitHub-release/tag guards partly inline in
YAML (not covered by test-versioning.sh); build/pack steps duplicated between ci.yml and release.yml
(extract a reusable workflow when tests arrive); a reminder test for the 1.0 major-regex switch.
nuget.org policy is **temporarily active until 2026-12-10** (repo does not exist yet); "Activate for
7 days" on nuget.org restarts the window. GitHub Actions behaviour itself is untested until the repo
exists (GitVersion on the runner, API tag creation, OIDC login).

## Final Recap
Specification extracted to `docs/specification.md`; minimal, legitimate `Torpor` package
(0.1.0-alpha.1, MIT, net10.0+net11.0, one real public interface) builds and packs cleanly; release
automation via Trusted Publishing is ready. Nothing was committed, pushed or published.

Pending decisions carried to the user (from review, not applied):
- Rename `IAotValueConverter` (the `Aot` prefix describes the how, not the capability) and/or move
  it to `Torpor.Mapping.Conversion` before the first publish — that version stays on nuget.org
  forever (later prereleases can still rename).
- Keep `net11.0` now or add it only with the first `#if NET11_0_OR_GREATER`.
- Owner `danfma` vs a nuget.org organization `Torpor` for a stronger prefix request.

## Deployment Plan
Progress (2026-12-03): steps 1–3 done — repo `danfma/Torpor` public with `main` pushed; squash-only
(PR title, blank body), delete branch on merge; environment `release` (reviewer `danfma`,
deployment branch `main`, secret `NUGET_USER`); `main` protected (PR required, `build` check strict,
linear history, enforced for admins). CI green on the runner, preview `0.1.0-alpha.1`.
Fix found on the first CI run: GitVersion build-server mode requires exactly one git remote, so
`scripts/test-versioning.sh` unsets `GITHUB_ACTIONS`; the CI preview step covers build-server mode.

1. First commit (Conventional Commits, e.g. `chore: bootstrap Torpor`) and create the **public**
   repo `github.com/danfma/Torpor`; push `main`. Do it before **2026-12-10** or click "Activate for
   7 days" on nuget.org → Trusted Publishing → "Torpor packages".
2. GitHub settings: environment `release` (required reviewers, deployment branches = `main`,
   secret `NUGET_USER=danfma`); branch protection on `main` (PRs + `CI` check, squash-only with PR
   title as message).
3. Wait for CI green; preview with `scripts/release-version.sh alpha` (expect `0.1.0-alpha.1`).
4. Actions → Release → Run workflow (`main`, channel `alpha`); approve the environment.
5. Confirm https://www.nuget.org/packages/Torpor shows 0.1.0-alpha.1 (README, MIT) and the policy
   became permanently active.
6. Send the prefix request e-mail in `docs/releasing.md` to account@nuget.org.
