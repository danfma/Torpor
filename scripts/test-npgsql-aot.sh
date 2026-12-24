#!/usr/bin/env bash
# Publishes the Npgsql scenarios (tests/Torpor.Npgsql.AotTests) and the Ordering sample
# (samples/Ordering/Ordering.App) as Native AOT, fails on any IL diagnostic, and runs both native
# binaries against the same PostgreSQL database. Used by the npgsql-aot CI job and (optionally)
# scripts/test-cloud.sh. Usage: scripts/test-npgsql-aot.sh [framework]
# The framework is net10.0 (the default) or net11.0, one that both projects declare.
#
# Database: TORPOR_TEST_PG when set; otherwise a throwaway digest-pinned container on a free port,
# removed on exit, also on failure. It is not started with --rm, so a container that dies during
# start-up keeps its logs for the error message. The torpor-aot-test label finds leftovers after a
# SIGKILL: docker rm -f $(docker ps -aq --filter label=torpor-aot-test)
# Image pinned for reproducibility; see CONTRIBUTING.md ("Pinned sandbox and test dependencies")
# and scripts/check-postgres-image.sh for renewal.
set -euo pipefail

if [ "$#" -gt 1 ] || [[ ! "${1:-net10.0}" =~ ^net[0-9]+\.[0-9]+$ ]]; then
  echo "test-npgsql-aot: usage: scripts/test-npgsql-aot.sh [framework], such as net11.0." >&2
  exit 2
fi

framework="${1:-net10.0}"
root="$(cd "$(dirname "$0")/.." && pwd)"
scenarios_project="$root/tests/Torpor.Npgsql.AotTests"
app_project="$root/samples/Ordering/Ordering.App"
image="postgres:18-alpine@sha256:8b91ad9fee480dd9c050dd82285299bd6922db2a7cf19afb00fdb936ec561ce5"
ready_timeout_seconds=60
work="$(mktemp -d "${TMPDIR:-/tmp}/torpor-npgsql-aot.XXXXXX")"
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

if [ -z "${TORPOR_TEST_PG:-}" ]; then
  if ! docker info > /dev/null 2>&1; then
    echo "test-npgsql-aot: Docker is not running and TORPOR_TEST_PG is not set." >&2
    echo "Start Docker, or export TORPOR_TEST_PG with a PostgreSQL connection string." >&2
    exit 1
  fi

  # Started before the publish, so PostgreSQL boots while the binary compiles. Docker picks the port.
  container="$(docker run --detach --label torpor-aot-test --publish 127.0.0.1::5432 \
    --env POSTGRES_USER=torpor --env POSTGRES_PASSWORD=torpor --env POSTGRES_DB=torpor \
    "$image")"
fi

# Up-to-date native intermediates let the next publish skip the Native AOT compiler, and with it
# every IL diagnostic: a run after a failed one would pass. Removing them (obj/Release/<framework>/<rid>/
# native) forces the whole-program analysis on every run; the IL builds, including the JIT test
# build, stay incremental.
publish_native() {
  local project="$1" name
  name="$(basename "$project")"

  rm -rf "$project/obj/Release/$framework"/*/native

  dotnet publish "$project" -c Release -f "$framework" -p:PublishAot=true \
    --use-current-runtime -o "$work/$name" 2>&1 | tee "$work/$name.publish.log"

  if grep -qE "(warning|error) IL[0-9]{4}" "$work/$name.publish.log"; then
    echo "test-npgsql-aot: the Native AOT publish of $name produced IL diagnostics." >&2
    exit 1
  fi
}

publish_native "$scenarios_project"
publish_native "$app_project"

if [ -n "$container" ]; then
  deadline=$(($(date +%s) + ready_timeout_seconds))

  # Over TCP: the image's init phase runs a temporary server on the Unix socket only.
  until docker exec "$container" pg_isready --quiet --host 127.0.0.1 --username torpor; do
    if [ "$(docker inspect --format '{{.State.Running}}' "$container" 2> /dev/null)" != "true" ]; then
      echo "test-npgsql-aot: the PostgreSQL container stopped before it was ready." >&2
      docker logs "$container" >&2 || true
      exit 1
    fi

    if [ "$(date +%s)" -ge "$deadline" ]; then
      echo "test-npgsql-aot: PostgreSQL was not ready after ${ready_timeout_seconds}s." >&2
      docker logs "$container" >&2 || true
      exit 1
    fi

    sleep 1
  done

  ports="$(docker port "$container" 5432/tcp)"
  first_port="${ports%%$'\n'*}"
  port="${first_port##*:}"
  export TORPOR_TEST_PG="Host=127.0.0.1;Port=$port;Username=torpor;Password=torpor;Database=torpor"
fi

# Without a database every scenario skips; --minimum-expected-tests turns that into a failure.
"$work/Torpor.Npgsql.AotTests/Torpor.Npgsql.AotTests" --minimum-expected-tests 1

# The sample prefers TORPOR_ORDERING_PG, so pin it to this database: an exported value must not
# redirect it. Exit code 0 means every expectation of its walkthrough held.
TORPOR_ORDERING_PG="$TORPOR_TEST_PG" "$work/Ordering.App/Ordering.App"
