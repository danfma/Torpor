#!/usr/bin/env bash
# Measures start-up and footprint of three minimal console apps that each read one order by id
# (benchmarks/Startup): Torpor and Dapper.AOT as Native AOT, EF Core as framework-dependent
# ReadyToRun (JIT; why in Startup.EntityFrameworkCore.csproj). Separate processes, not
# BenchmarkDotNet. Usage: scripts/measure-startup.sh [launches]   (default 20)
#
# Per variant: time to first query (process launch to the end of the first query, P50 and P95),
# peak RSS from /usr/bin/time (-l on macOS, -v on Linux; P50 and P95) and the size of what was
# published (one value). The launches are interleaved across variants, after one untimed priming
# launch each, so every timed launch starts a new process with a warm OS file cache.
#
# Database: TORPOR_STARTUP_PG when set (it must hold the Ordering schema and the probe row);
# otherwise a throwaway postgres:17-alpine container, removed on exit, also on failure.
# Leftovers after a SIGKILL: docker rm -f $(docker ps -aq --filter label=torpor-startup)
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
launches="${1:-20}"
image="postgres:17-alpine"
ready_timeout_seconds=60
work="$(mktemp -d "${TMPDIR:-/tmp}/torpor-startup.XXXXXX")"
container=""

cleanup() {
  if [ -n "$container" ]; then
    docker rm --force "$container" > /dev/null 2>&1 || true
  fi

  rm -rf "$work"
}

trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

if ! command -v python3 > /dev/null 2>&1; then
  echo "measure-startup: python3 is required to time the launches." >&2
  exit 1
fi

case "$(uname -s)" in
  Darwin) time_flag="-l" ;;
  Linux)
    time_flag="-v"

    # GNU time; the shell's time keyword cannot report peak RSS.
    if [ ! -x /usr/bin/time ]; then
      echo "measure-startup: /usr/bin/time is required (GNU time, package 'time')." >&2
      exit 1
    fi
    ;;
  *)
    echo "measure-startup: unsupported OS $(uname -s)." >&2
    exit 1
    ;;
esac

if [ -z "${TORPOR_STARTUP_PG:-}" ]; then
  if ! docker info > /dev/null 2>&1; then
    echo "measure-startup: Docker is not running and TORPOR_STARTUP_PG is not set." >&2
    exit 1
  fi

  # Started before the publishes, so PostgreSQL boots while the binaries compile.
  container="$(docker run --detach --label torpor-startup --cpus 2 --memory 2g \
    --publish 127.0.0.1::5432 \
    --env POSTGRES_USER=torpor --env POSTGRES_PASSWORD=torpor --env POSTGRES_DB=torpor \
    "$image")"
fi

publish() {
  local name="$1"
  shift

  echo "measure-startup: publishing $name"

  # Up-to-date native intermediates let a publish skip the Native AOT compiler and its IL
  # diagnostics, so the warning count below would read 0 on a re-run (see test-npgsql-aot.sh).
  rm -rf "$root/benchmarks/Startup/$name"/obj/Release/net10.0/*/native

  dotnet publish "$root/benchmarks/Startup/$name" -c Release --use-current-runtime \
    -o "$work/$name" "$@" > "$work/$name.publish.log" 2>&1 || {
    cat "$work/$name.publish.log" >&2
    exit 1
  }

  local warnings
  warnings="$(grep -cE "warning (IL|AOT)[0-9]{4}" "$work/$name.publish.log" || true)"
  echo "measure-startup: $name published with $warnings IL/AOT warning(s)"
}

publish Startup.Torpor
publish Startup.DapperAot
publish Startup.EntityFrameworkCore --self-contained false -p:PublishReadyToRun=true

if [ -n "$container" ]; then
  deadline=$(($(date +%s) + ready_timeout_seconds))

  # Over TCP: the image's init phase runs a temporary server on the Unix socket only.
  until docker exec "$container" pg_isready --quiet --host 127.0.0.1 --username torpor; do
    if [ "$(docker inspect --format '{{.State.Running}}' "$container" 2> /dev/null)" != "true" ]; then
      echo "measure-startup: the PostgreSQL container stopped before it was ready." >&2
      docker logs "$container" >&2 || true
      exit 1
    fi

    if [ "$(date +%s)" -ge "$deadline" ]; then
      echo "measure-startup: PostgreSQL was not ready after ${ready_timeout_seconds}s." >&2
      docker logs "$container" >&2 || true
      exit 1
    fi

    sleep 1
  done

  # The sample's own DDL, then the one row every variant reads.
  docker exec -i "$container" psql --quiet --username torpor --dbname torpor \
    < "$root/samples/Ordering/Ordering.Persistence/Schema/orders.postgresql.sql"

  docker exec "$container" psql --quiet --username torpor --dbname torpor --command \
    "INSERT INTO orders (id, number, status, notes, placed_at, version, total_amount, total_currency) VALUES ('00000000-0000-4000-8000-000000000001', '2026-000001', 'placed', 'Seeded order', '2026-12-01T12:00:00Z', 1, 100.90, 'BRL') ON CONFLICT DO NOTHING"

  port="$(docker port "$container" 5432/tcp | head -n 1 | sed 's/.*://')"
  export TORPOR_STARTUP_PG="Host=127.0.0.1;Port=$port;Username=torpor;Password=torpor;Database=torpor"
fi

python3 - "$work" "$launches" "$time_flag" << 'PYTHON'
import math
import os
import re
import subprocess
import sys
import time

work, launches, time_flag = sys.argv[1], int(sys.argv[2]), sys.argv[3]

# (label, executable, what the size column measures)
variants = [
    ("Torpor (Native AOT)", "Startup.Torpor", "native executable"),
    ("Dapper.AOT (Native AOT)", "Startup.DapperAot", "native executable"),
    ("EF Core (ReadyToRun, JIT)", "Startup.EntityFrameworkCore", "publish folder, without the .NET runtime"),
]


def launch(executable):
    started = time.time_ns() // 1000
    result = subprocess.run(
        ["/usr/bin/time", time_flag, os.path.join(work, executable, executable)],
        capture_output=True,
        text=True,
    )

    if result.returncode != 0:
        raise SystemExit(f"{executable} failed ({result.returncode}):\n{result.stdout}{result.stderr}")

    completed = int(re.search(r"first-query-completed-unix-us=(\d+)", result.stdout).group(1))

    if time_flag == "-l":
        rss = int(re.search(r"(\d+)\s+maximum resident set size", result.stderr).group(1))
    else:
        rss = int(re.search(r"Maximum resident set size \(kbytes\): (\d+)", result.stderr).group(1)) * 1024

    return (completed - started) / 1000.0, rss


def percentile(values, p):
    # Linear interpolation between closest ranks (the same method as numpy's default).
    ordered = sorted(values)
    rank = (len(ordered) - 1) * p / 100.0
    low, high = math.floor(rank), math.ceil(rank)

    return ordered[low] + (ordered[high] - ordered[low]) * (rank - low)


def size_of(executable, kind):
    folder = os.path.join(work, executable)

    if kind == "native executable":
        return os.path.getsize(os.path.join(folder, executable))

    return sum(
        os.path.getsize(os.path.join(directory, name))
        for directory, _, names in os.walk(folder)
        for name in names
        if not name.endswith((".pdb", ".dbg"))
    )


for _, executable, _ in variants:
    launch(executable)  # priming launch, not recorded

samples = {executable: ([], []) for _, executable, _ in variants}

for _ in range(launches):
    for _, executable, _ in variants:
        elapsed, rss = launch(executable)
        samples[executable][0].append(elapsed)
        samples[executable][1].append(rss)

print()
print(f"{launches} launches per variant, interleaved; times in ms, RSS in MiB, sizes in MiB.")
print()
print("| Variant | First query P50 | First query P95 | Peak RSS P50 | Peak RSS P95 | Size | Size measures |")
print("|---|---:|---:|---:|---:|---:|---|")

for label, executable, kind in variants:
    times, rss = samples[executable]
    mib = 1024 * 1024
    print(
        f"| {label} | {percentile(times, 50):.1f} | {percentile(times, 95):.1f} "
        f"| {percentile(rss, 50) / mib:.1f} | {percentile(rss, 95) / mib:.1f} "
        f"| {size_of(executable, kind) / mib:.1f} | {kind} |"
    )
PYTHON
