# Contributing to Torpor ORM

## Development

- `dotnet test --solution Torpor.slnx` runs every suite, including the PostgreSQL integration tests
  (Testcontainers, so Docker must be running).
- `tests/Torpor.Allocations.Tests` passes only in Release: its allocation pins (for example
  `ReadOnlyAllocationTests.ReadOnlyFetchSavesTheSnapshotOfEachChild` and the statement-log pins)
  fail in Debug. Run it with `dotnet test --project tests/Torpor.Allocations.Tests -c Release`.
  CI runs `dotnet test --solution Torpor.slnx -c Release`, which is the command to use to match it.
  The Npgsql AOT test project targets two frameworks and its scenarios use fixed schema names, so
  with `TORPOR_TEST_PG` set, add `--max-parallel-test-modules 1` to keep the two from sharing the
  database at once.
- CI's `npgsql-aot` job (required on `main`) and `aot-spikes` job cover Native AOT compilation
  routinely. `npgsql-aot` reports the outcome of one job per framework, `net10.0` and `net11.0`,
  which run in parallel. `scripts/test-npgsql-aot.sh [framework]` (default `net10.0`) remains
  available for optional runs: it publishes the
  PostgreSQL scenarios and `samples/Ordering/Ordering.App` as Native AOT, fails on any IL
  diagnostic and runs both against `TORPOR_TEST_PG`, or against a throwaway container using the
  digest-pinned `postgres:18-alpine` image defined in that script (kept in step with
  `PostgresContainer.Image` and `ReferenceDatabase.Image`, verified by
  `scripts/check-postgres-image.sh`).
- PostgreSQL scenarios run in parallel against one shared database: filter queries by the
  scenario's own identifiers or keys, and when an assertion compares whole-table queries, read
  them in a single `REPEATABLE READ` snapshot.
- `scripts/test-release-notes.sh` needs git-cliff on the `PATH`
  (`scripts/install-git-cliff.sh <directory>`, Linux only).
- A project that references `Torpor` through a `ProjectReference` (not the package) does not get
  `build/Torpor.targets`. It must add `Torpor.Generated` to `InterceptorsNamespaces` itself, as
  `samples/Ordering/Ordering.App/Ordering.App.csproj` does:
  `<InterceptorsNamespaces>$(InterceptorsNamespaces);Torpor.Generated</InterceptorsNamespaces>`.
  Without it, an `AliasToBean<T>()` call fails with `CS9137`.
- The Husky.Net `commit-msg` hook installs on the first local build and checks Conventional Commits
  via `scripts/check-commit-message.sh`. Native AOT compilation is covered by CI (`npgsql-aot` and
  `aot-spikes`) rather than a pre-commit hook.
- The `post-checkout`, `post-merge` and `post-rewrite` hooks refresh the local
  [Trail](https://www.npmjs.com/package/@trailhq/trail-code) code map (`.trail/cache/`, not
  committed) via `scripts/update-trail.sh` after a switch, new worktree, pull, merge or rebase. They
  do nothing when `trail` is not installed, and otherwise add about 3 seconds per refresh. They do
  not run on `reset`, `cherry-pick` or `stash pop`: run `trail build --no-gitignore --no-ignore`
  after those. `HUSKY=0` skips the hooks.

## Pull request titles and breaking changes

The PR title is public release-note text, so it says what a user gains. A breaking PR (`!` in the
title) has a `## Breaking` section (not only a `**Breaking:**` line) in its body that says how a
user migrates, in short plain text: the release notes copy it only without subheadings, code blocks,
HTML or mentions (see [Release notes](docs/releasing.md#release-notes)).

## Run the sample

`samples/Ordering/Ordering.App` is a Native AOT console app that walks one order through the public
API (add, commit, reload, update, roll back) and checks each step. It reads a PostgreSQL connection
string from `TORPOR_ORDERING_PG`, falling back to `TORPOR_TEST_PG`. Exit codes: 0 success, 1 a
failed expectation, 2 no connection string, 3 an unexpected error.

After that walkthrough the app demonstrates tenant routing (ADR-0013): it creates one throwaway
database (`ordering_tenant_*`) and two schemas in the configured database, runs a second host over
them and drops them again. The role therefore needs `CREATEDB` and `CREATE` on the database (the
container below has both); without them the app ends with exit code 3 after the first walkthrough.

```sh
pg_image="$(sed -n 's/^image="\([^"]*\)".*/\1/p' scripts/test-npgsql-aot.sh)"
docker run --rm -d --name torpor-sample --publish 127.0.0.1::5432 -e POSTGRES_USER=torpor \
  -e POSTGRES_PASSWORD=torpor -e POSTGRES_DB=torpor "$pg_image"
until docker exec torpor-sample pg_isready --host 127.0.0.1 --username torpor; do sleep 1; done
port="$(docker port torpor-sample 5432/tcp | sed -n '1s/.*://p')"
TORPOR_ORDERING_PG="Host=127.0.0.1;Port=$port;Username=torpor;Password=torpor;Database=torpor" \
  dotnet run --project samples/Ordering/Ordering.App -c Release -f net10.0
docker rm -f torpor-sample
```

`scripts/test-npgsql-aot.sh` publishes and runs it as a native binary; CI does so for `net10.0` and
`net11.0`.

## Run the tests in a cloud sandbox

`scripts/test-cloud.sh` runs the Release solution suite (`dotnet build` and
`dotnet test --solution Torpor.slnx -c Release`, including `Torpor.Allocations.Tests` on `net10.0`
and `net11.0` and the PostgreSQL Testcontainers suites) and optional Native AOT suites
(`scripts/test-npgsql-aot.sh` and `scripts/test-aot-spikes.sh`) in a throwaway Docker cloud sandbox
(default) or a reusable named sandbox (`--reuse NAME`, signed in via `sbx login`), avoiding local
Docker and full suite runs. Native AOT compilation is covered routinely by CI's `npgsql-aot` and
`aot-spikes` jobs, so `--no-aot` is the normal option for verification runs and running the AOT
steps in the script is optional.

- **Tests committed `HEAD` only:** the sandbox receives a `git archive` of `HEAD` (pass
  `--repo PATH` for another worktree); uncommitted working-tree edits are ignored.
- **Spends sandbox credits:** each run bills cloud compute for the `--size` shape (default
  `medium`: 4 vCPU / 8 GiB) until the sandbox is deleted (or stopped with `--reuse`) on exit,
  Ctrl+C/TERM/HUP, or `--ttl` (default `1h`).
- **Reusable sandboxes (`--reuse NAME`):** keeps a named sandbox for **sequential** test runs
  (guarded by a local per-name lock and a remote `~/run.pid` check) instead of paying cold
  bootstrap every time. On reuse it checks CPU, memory, pinned image, and the
  `~/.torpor-reuse-owner` marker (exits `2` on invalid name, occupied lock, active run, or
  shape/image/owner mismatch), extends TTL when under `15m` (capped at `TTL/2`) remain (or
  recreates if TTL cannot be extended), wakes a stopped sandbox with the same ID, skips `apt-get`
  and `dotnet-install.sh` when the required SDK, runtime, and (for AOT) `clang`/`zlib1g-dev` are
  already installed, and includes `dhi.io` upfront so one sandbox handles both `--no-aot` and AOT
  runs. Each run cleans lingering `~/run.pid` and Docker containers/volumes (preserving pulled
  images) and suspends the sandbox via `sbx --cloud stop` when finished (if it was already deleted
  externally, cleanup warns and keeps the original exit status). Remove it when you are done with
  `sbx --cloud rm --force NAME`.
- **Results location:** logs (`test.log`) and `TestResults` land in
  `TestResults/cloud/<sandbox name>/` (or `<name>-<timestamp>-<pid>/` with `--reuse`) under the
  target repository (git-ignored).
- **Selected runs:** `--no-aot` skips the Native AOT scripts (recommended for routine verification,
  leaving AOT to CI), `--aot-only` runs only `scripts/test-npgsql-aot.sh` and
  `scripts/test-aot-spikes.sh` (the Npgsql one on `net10.0` only, so it does not cover the `net11.0`
  leg of CI's `npgsql-aot`), and `--project PATH [-- <dotnet test args>]` runs a single project
  instead of `Torpor.slnx`.

```sh
scripts/test-cloud.sh --no-aot
scripts/test-cloud.sh --no-aot --reuse torpor-tests --project tests/Torpor.Tests
scripts/test-cloud.sh --aot-only --size medium
sbx --cloud rm --force torpor-tests
```

### Cloud sandbox exit codes

`scripts/test-cloud.sh` and `scripts/run-benchmarks-cloud.sh` share the `scripts/lib/sbx-cloud.sh`
sandbox runner and exit codes:

| Code | Meaning |
| --- | --- |
| 0 | All selected tests passed, or `run-benchmarks.sh` exited with 0 in the sandbox. |
| 1 | A local or sandbox runner failure (see the causes below). |
| 2 | A bad argument (plus `--no-aot`/`--aot-only`/`--project`/`--reuse` validation, concurrent use, or shape/image/owner mismatches, or missing AOT scripts on `HEAD` in `test-cloud.sh`, and invalid `--compare`/`--rounds`/`--artifacts` or mismatched SDK/runtime refs in `run-benchmarks-cloud.sh`). |
| 3 | Benchmark runner only: `run-benchmarks.sh` exited with 3 in the sandbox (NA, failed benchmark, or nothing ran); with `--compare`, in any run of either side, and the remaining runs still ran. |
| 4 | The sandbox's removal (or stop with `--reuse`) could not be confirmed: the action failed, or listing the sandboxes failed or still shows it running/unexpected. It overrides any other code; the message names the sandbox and the command to stop/remove it, and `--ttl` deletes it at the latest. |
| 5 | The test or benchmark run failed inside the sandbox, or stopped without writing an exit status (killed, e.g., out of memory). With `--compare`, the first such run stops the remaining ones. Results and logs are downloaded before exiting when reachable. |
| 129, 130, 143 | Hang-up (`HUP`), Ctrl+C (`INT`), or `TERM` stopped the script. |

Causes of exit code `1`:

- reading `HEAD`'s SDK or runtime config (or the `--compare` ref);
- `sbx` preflight (`command -v sbx` or `sbx --cloud ls --format json`);
- `git archive`, creating the sandbox or reading its ID, uploading sources, or sandbox setup
  (packages, `dotnet-install.sh` SHA-256 check, .NET, Docker);
- starting or polling the run (five failed polls in a row), `--ttl` deadline reached (after
  attempting to pull partial logs), packaging, downloading, or safely unpacking the archive, or
  an unreadable exit file;
- with `--reuse`: lock root/directory errors, waking or inspecting the sandbox, reading or writing
  `~/.torpor-reuse-owner`, checking `~/run.pid`, re-checking TTL, or cleaning prior run state.

### Pinned sandbox and test dependencies

These pins ensure test and benchmark runs are reproducible across CI, local runs, and throwaway
sandboxes, and fail closed if an upstream installer changes unexpectedly:

- **`dotnet-install.sh` SHA-256 (`SBX_DOTNET_INSTALL_SHA256` in `scripts/lib/sbx-cloud.sh`):**
  verified with `sha256sum` inside every cloud sandbox before executing the downloaded script; a
  mismatch aborts setup and prints renewal instructions. To renew: download
  `https://builds.dotnet.microsoft.com/dotnet/scripts/v1/dotnet-install.sh`, inspect the diff,
  compute `sha256sum`, and update `SBX_DOTNET_INSTALL_SHA256` in `scripts/lib/sbx-cloud.sh`.
- **`sbx` "shell" kit image (`SBX_CLOUD_IMAGE` in `scripts/lib/sbx-cloud.sh`):** pinned by OCI
  digest so base distro/runtime drift does not break sandbox setup. To renew: inspect the new
  manifest with `docker buildx imagetools inspect docker.io/sbx/shell:latest`, update
  `SBX_CLOUD_IMAGE` in `scripts/lib/sbx-cloud.sh`, and validate with both
  `scripts/test-cloud.sh` and
  `scripts/run-benchmarks-cloud.sh -- --filter '*IdentityMapHitBenchmarks.TorporGet' --job short`.
- **`postgres:18-alpine` image (`@sha256:` digest):** pinned by multi-arch OCI digest (`x86_64` and
  `arm64`) so local containers, CI, and Testcontainers test identically. To renew: run
  `docker buildx imagetools inspect postgres:18-alpine`, update the digest identically in every
  test/AOT file that carries it (`scripts/test-npgsql-aot.sh`,
  `tests/Torpor.Npgsql.IntegrationTests/PostgresContainer.cs`, and
  `tests/Torpor.Reference.NHibernate/Database/ReferenceDatabase.cs`), and run
  `scripts/check-postgres-image.sh` (which CI enforces across the whole repository).

## Run the benchmarks

Results and method: `docs/benchmarks/0001-walking-skeleton.md`. Each script starts a throwaway
`postgres:17-alpine` container (or uses `TORPOR_BENCH_PG` / `TORPOR_STARTUP_PG`) and removes it.

```sh
scripts/run-benchmarks.sh --filter '*' --launchCount 3   # BenchmarkDotNet, JIT, every library
scripts/measure-startup.sh                               # start-up and footprint, 20 launches
```

To keep a run independent of how busy your machine is, `scripts/run-benchmarks-cloud.sh` runs the
same `run-benchmarks.sh` on a throwaway Docker cloud sandbox (`sbx`, sign in once with `sbx login`),
which spends sandbox credits for the selected shape.
It benchmarks the committed `HEAD`, uses a medium sandbox (4 vCPU / 8 GiB, linux/amd64) by default,
copies the results to `BenchmarkDotNet.Artifacts/cloud/<sandbox name>/`, and removes the sandbox on
exit, also on failure or Ctrl+C. A `--ttl` deadline (default 4h) deletes the sandbox if the script
itself dies; it also ends a run that takes longer, so give a long run a longer TTL. Native AOT runs
(`--runtimes nativeaot10.0`) work too: the sandbox then also installs the AOT toolchain (clang,
zlib1g-dev), and every benchmark is compiled natively first, so their default `--ttl` is 6h.

```sh
scripts/run-benchmarks-cloud.sh -- --filter '*' --launchCount 3          # the published run
scripts/run-benchmarks-cloud.sh --size large -- --filter '*GetById*' --job short
scripts/run-benchmarks-cloud.sh -- --filter '*EndToEnd*.Torpor' '*EndToEnd*.DapperAot' \
  '*.TorporStateless*' --runtimes nativeaot10.0                          # end-to-end, Native AOT
```

Separate sandboxes differ by more than the 2% gates: identical code moved 2 to 5 points between
them (`docs/benchmarks/0004-tracker-query-path.md`, "`main` against the branch"). For a gate that
compares a branch with `main`, use `--compare <ref>`: one sandbox receives both `<ref>` (base) and
`HEAD` (head) and runs the same arguments on each, interleaved for `--rounds` rounds (default 2;
odd rounds base first, even rounds head first). Each run is a full `run-benchmarks.sh`, with its own
fresh PostgreSQL container, since the two refs may differ in schema. It costs about 2 × `--rounds`
single runs of sandbox time, so the default `--ttl` is the single-run default times `--rounds` (8h,
12h for Native AOT). The refs must pin the same SDK and runtime versions. Results land in
`BenchmarkDotNet.Artifacts/cloud/<sandbox name>/{base,head}/round-N/`, and at the end
`scripts/compare-benchmarks.sh` prints, per benchmark row, the P50 of each round on each side, the
median of the rounds and head's delta against base (also saved as `summary.md` there; run it again
on that folder at any time). Allocations are not in the summary: read them from the reports.

```sh
scripts/run-benchmarks-cloud.sh --compare main -- --filter '*NpgsqlRow*' --launchCount 3
scripts/run-benchmarks-cloud.sh --compare main --rounds 3 -- --filter '*NpgsqlRow*' \
  --runtimes nativeaot10.0                                               # the same gate, Native AOT
scripts/compare-benchmarks.sh BenchmarkDotNet.Artifacts/cloud/<sandbox name>
```

Exit codes of `scripts/run-benchmarks.sh`:

| Code | Meaning |
| --- | --- |
| 0 | Every selected benchmark was measured, or the arguments were an information request: `--info`, `--help` or `--version` alone, or `--list flat`/`--list tree` with at most one filter (`--filter` or `-f` with its patterns, or `--filter=pattern`). |
| 1 | Docker is not running and `TORPOR_BENCH_PG` is not set; the PostgreSQL container stopped or was not ready within 60 s; or the benchmark project failed to build. |
| 3 | A benchmark failed: NA (BenchmarkDotNet could not build or run it, for example reflection under Native AOT), one of its launches failed after an earlier one measured, or one of its processes exited with a non-zero code. Also a critical validation error, or nothing ran (a filter that matches nothing, arguments BenchmarkDotNet rejects). The end of the log lists what failed. |
| 130, 143 | Ctrl+C or TERM stopped it. |
| Any other | The benchmark host crashed before BenchmarkDotNet reported, for example a store verification failed. |

The exit codes of `scripts/run-benchmarks-cloud.sh` follow the shared table in
[Cloud sandbox exit codes](#cloud-sandbox-exit-codes) above (results are copied back for 0, 3,
and 5, as well as partial logs on `--ttl` deadline).

The EF Core baseline (`benchmarks/Baselines/Ordering.EntityFrameworkCore`) commits its compiled
model. After changing `OrderEntityConfiguration`, regenerate it from that folder with dotnet-ef,
which is not in the tool manifest so CI does not restore it:

```sh
dotnet tool install --global dotnet-ef --version 10.0.15
dotnet ef dbcontext optimize -c CompiledOrderingContext -o CompiledModel/Generated \
  -n Ordering.EntityFrameworkCore.CompiledModel.Generated
```
