# Contributing to Torpor ORM

## Development

- `dotnet test --solution Torpor.slnx` runs every suite, including the PostgreSQL integration tests
  (Testcontainers, so Docker must be running).
- `scripts/test-npgsql-aot.sh` publishes the PostgreSQL scenarios as Native AOT, fails on any IL
  diagnostic and runs them against `TORPOR_TEST_PG`, or against a throwaway `postgres:17-alpine`
  container when that variable is unset. CI's `npgsql-aot` job runs the same script.
- The Husky.Net hooks install on the first local build:
  - `commit-msg` checks Conventional Commits;
  - `pre-commit` runs `scripts/test-npgsql-aot.sh` when the staged files touch `src/`, `samples/`,
    `tests/Torpor.Npgsql*`, `tests/Torpor.Testing.*`, the script, the hook itself or the build files
    (`Directory.Build.props`, `Directory.Packages.props`, `global.json`, `Torpor.slnx`). It builds
    the working tree, not the staged snapshot. It fails if neither Docker nor `TORPOR_TEST_PG` is
    available; `git commit --no-verify` is the explicit way to skip it.
