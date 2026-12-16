# Contributing to Torpor ORM

## Development

- `dotnet test --solution Torpor.slnx` runs every suite, including the PostgreSQL integration tests
  (Testcontainers, so Docker must be running).
- `tests/Torpor.Allocations.Tests` passes only in Release: its allocation pins (for example
  `ReadOnlyAllocationTests.ReadOnlyFetchSavesTheSnapshotOfEachChild` and the statement-log pins)
  fail in Debug. Run it with `dotnet test --project tests/Torpor.Allocations.Tests -c Release`.
  CI runs `dotnet test --solution Torpor.slnx -c Release`, which is the command to use to match it.
- `scripts/test-npgsql-aot.sh` publishes the PostgreSQL scenarios and `samples/Ordering/Ordering.App`
  as Native AOT, fails on any IL diagnostic and runs both against `TORPOR_TEST_PG`, or against a
  throwaway `postgres:18-alpine` container when that variable is unset. CI's `npgsql-aot` job runs
  the same script.
- PostgreSQL scenarios run in parallel against one shared database: filter queries by the
  scenario's own identifiers or keys, and when an assertion compares whole-table queries, read
  them in a single `REPEATABLE READ` snapshot.
- A project that references `Torpor` through a `ProjectReference` (not the package) does not get
  `build/Torpor.targets`. It must add `Torpor.Generated` to `InterceptorsNamespaces` itself, as
  `samples/Ordering/Ordering.App/Ordering.App.csproj` does:
  `<InterceptorsNamespaces>$(InterceptorsNamespaces);Torpor.Generated</InterceptorsNamespaces>`.
  Without it, an `AliasToBean<T>()` call fails with `CS9137`.
- The Husky.Net hooks install on the first local build:
  - `commit-msg` checks Conventional Commits;
  - `pre-commit` runs `scripts/test-npgsql-aot.sh` when the staged files touch `src/`, `samples/`,
    `tests/Torpor.Npgsql*`, `tests/Torpor.Testing.*`, the script, the hook itself or the build files
    (`Directory.Build.props`, `Directory.Packages.props`, `global.json`, `Torpor.slnx`). It builds
    the working tree, not the staged snapshot. It fails if neither Docker nor `TORPOR_TEST_PG` is
    available; `git commit --no-verify` is the explicit way to skip it.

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
docker run --rm -d --name torpor-sample --publish 127.0.0.1::5432 -e POSTGRES_USER=torpor \
  -e POSTGRES_PASSWORD=torpor -e POSTGRES_DB=torpor postgres:18-alpine
until docker exec torpor-sample pg_isready --host 127.0.0.1 --username torpor; do sleep 1; done
port="$(docker port torpor-sample 5432/tcp | head -n 1 | sed 's/.*://')"
TORPOR_ORDERING_PG="Host=127.0.0.1;Port=$port;Username=torpor;Password=torpor;Database=torpor" \
  dotnet run --project samples/Ordering/Ordering.App -c Release
docker rm -f torpor-sample
```

`scripts/test-npgsql-aot.sh` publishes and runs it as a native binary, as CI does.

## Run the benchmarks

Results and method: `docs/benchmarks/0001-walking-skeleton.md`. Each script starts a throwaway
`postgres:17-alpine` container (or uses `TORPOR_BENCH_PG` / `TORPOR_STARTUP_PG`) and removes it.

```sh
scripts/run-benchmarks.sh --filter '*' --launchCount 3   # BenchmarkDotNet, JIT, every library
scripts/measure-startup.sh                               # start-up and footprint, 20 launches
```

To keep a run independent of how busy your machine is, `scripts/run-benchmarks-cloud.sh` runs the
same `run-benchmarks.sh` on a throwaway Docker cloud sandbox (`sbx`, sign in once with `sbx login`).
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
  --runtimes nativeaot10.0                                               # end-to-end, Native AOT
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

Exit codes of `scripts/run-benchmarks-cloud.sh` (the results are copied back for 0, 3 and 5):

| Code | Meaning |
| --- | --- |
| 0 | `run-benchmarks.sh` exited with 0 in the sandbox. |
| 1 | A local or sandbox step failed: reading the SDK version or the benchmark TargetFramework from `HEAD` (or the `--compare` ref), `git archive`, creating the sandbox or reading its ID, uploading the source, the setup (packages, .NET, Docker), starting the run, packaging, downloading or unpacking the results; contact with the sandbox was lost (five failed polls in a row); the `--ttl` elapsed before the run ended; or the run's exit status could not be read. |
| 2 | A bad argument: an unknown option, an invalid `--size`, `--ttl` or `--rounds`, `--rounds` without `--compare`, a `--compare` ref that is not a commit, refs that pin different SDK or runtime versions, nothing after `--`, or `--artifacts` (`-a`). |
| 3 | `run-benchmarks.sh` exited with 3 in the sandbox (see above); with `--compare`, in any run of either side (an NA on either side), and the remaining runs still ran. |
| 4 | The sandbox's removal could not be confirmed: removing it failed, or listing the sandboxes failed or still shows it. It overrides any other code; the message names the sandbox and the command that removes it, and its TTL deletes it at the latest. |
| 5 | The run failed inside the sandbox: `run-benchmarks.sh` exited with a code other than 0 or 3 (PostgreSQL did not start, the build failed, the host crashed), or the run stopped without an exit status (killed, for example out of memory). With `--compare`, the first such run stops the remaining ones. |
| 129, 130, 143 | A hang-up, Ctrl+C or TERM stopped the script. |

The EF Core baseline (`benchmarks/Baselines/Ordering.EntityFrameworkCore`) commits its compiled
model. After changing `OrderEntityConfiguration`, regenerate it from that folder with dotnet-ef,
which is not in the tool manifest so CI does not restore it:

```sh
dotnet tool install --global dotnet-ef --version 10.0.15
dotnet ef dbcontext optimize -c CompiledOrderingContext -o CompiledModel/Generated \
  -n Ordering.EntityFrameworkCore.CompiledModel.Generated
```
