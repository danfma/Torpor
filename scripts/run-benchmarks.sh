#!/usr/bin/env bash
# Runs the BenchmarkDotNet suite (benchmarks/Torpor.Benchmarks) against one PostgreSQL database
# shared by every library. Arguments go to BenchmarkDotNet, for example:
#   scripts/run-benchmarks.sh --filter '*' --launchCount 3      # the published run
#   scripts/run-benchmarks.sh --filter '*GetById*' --job short  # a quick look
#   scripts/run-benchmarks.sh --filter '*EndToEnd*.Torpor' '*EndToEnd*.DapperAot' \
#     --runtimes nativeaot10.0                                    # end-to-end under Native AOT
#   scripts/run-benchmarks.sh --filter '*ParameterBinder*' '*IdentityMapHit*Torpor*' \
#     '*CleanFlush*Torpor*' --runtimes nativeaot10.0 --launchCount 3  # unit of work, Native AOT
# Under Native AOT only Torpor and Dapper.AOT run: EF Core, Dapper and NHibernate need reflection.
# Exit status: 0 measured (or an information request), 1 Docker, PostgreSQL or the build failed,
# 3 benchmarks failed or nothing ran, 130/143 Ctrl+C or TERM, any other code the benchmark host
# crashed. CONTRIBUTING.md ("Run the benchmarks") lists every case behind each code.
#
# Database: TORPOR_BENCH_PG when set; otherwise one throwaway Docker container with fixed resource
# limits (TORPOR_BENCH_CPUS, default 2; TORPOR_BENCH_MEMORY, default 2g), removed on exit, also on
# failure. Every BenchmarkDotNet process inherits TORPOR_BENCH_PG, so they all use that container.
# The torpor-bench label finds leftovers after a SIGKILL: docker rm -f $(docker ps -aq --filter label=torpor-bench)
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
project="$root/benchmarks/Torpor.Benchmarks"
image="postgres:17-alpine" # kept at 17 so runs compare with the earlier notes; the test suites moved to 18 (2026-12-08)
cpus="${TORPOR_BENCH_CPUS:-2}"
memory="${TORPOR_BENCH_MEMORY:-2g}"
ready_timeout_seconds=60
container=""
run_pid=""

# Signals the benchmark run and every process under it (dotnet run, the benchmark host and the
# BenchmarkDotNet child it is measuring), deepest first.
stop_tree() {
  local pid="$1" child

  for child in $(pgrep -P "$pid" 2> /dev/null); do
    stop_tree "$child"
  done

  kill -TERM "$pid" 2> /dev/null || true
}

cleanup() {
  if [ -n "$run_pid" ]; then
    stop_tree "$run_pid"
    wait "$run_pid" 2> /dev/null || true
  fi

  if [ -n "$container" ]; then
    docker rm --force "$container" > /dev/null 2>&1 || true
  fi
}

trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

if [ -z "${TORPOR_BENCH_PG:-}" ]; then
  if ! docker info > /dev/null 2>&1; then
    echo "run-benchmarks: Docker is not running and TORPOR_BENCH_PG is not set." >&2
    exit 1
  fi

  container="$(docker run --detach --label torpor-bench --cpus "$cpus" --memory "$memory" \
    --publish 127.0.0.1::5432 \
    --env POSTGRES_USER=torpor --env POSTGRES_PASSWORD=torpor --env POSTGRES_DB=torpor \
    "$image")"

  deadline=$(($(date +%s) + ready_timeout_seconds))

  # Over TCP: the image's init phase runs a temporary server on the Unix socket only.
  until docker exec "$container" pg_isready --quiet --host 127.0.0.1 --username torpor; do
    if [ "$(docker inspect --format '{{.State.Running}}' "$container" 2> /dev/null)" != "true" ]; then
      echo "run-benchmarks: the PostgreSQL container stopped before it was ready." >&2
      docker logs "$container" >&2 || true
      exit 1
    fi

    if [ "$(date +%s)" -ge "$deadline" ]; then
      echo "run-benchmarks: PostgreSQL was not ready after ${ready_timeout_seconds}s." >&2
      docker logs "$container" >&2 || true
      exit 1
    fi

    sleep 1
  done

  port="$(docker port "$container" 5432/tcp | head -n 1 | sed 's/.*://')"
  export TORPOR_BENCH_PG="Host=127.0.0.1;Port=$port;Username=torpor;Password=torpor;Database=torpor"

  # The environment the report records.
  echo "// PostgreSQL container: $image, $(docker inspect --format 'NanoCpus={{.HostConfig.NanoCpus}} Memory={{.HostConfig.Memory}}' "$container")"
  echo "// $(docker exec "$container" psql --username torpor --tuples-only --no-align --command 'SELECT version()')"
  echo "// Docker: $(docker info --format 'server {{.ServerVersion}}, {{.OperatingSystem}}, {{.NCPU}} CPUs, {{.MemTotal}} bytes')"
fi

cd "$root"

# In the background, so a signal runs the cleanup at once instead of after the run (bash defers traps
# while a foreground command runs). Standard input stays the terminal for BenchmarkDotNet's prompt.
dotnet run --project "$project" -c Release -- "$@" <&0 &
run_pid=$!
status=0
wait "$run_pid" || status=$?
run_pid=""
exit "$status"
