#!/usr/bin/env bash
# Design spike (docs/design/session-context-spike.md): publishes samples/Ordering/Ordering.ContextSpike
# as Native AOT, fails on any IL diagnostic, and runs the native binary against PostgreSQL; then runs
# the same walkthrough under the JIT. Database: TORPOR_TEST_PG, or a throwaway Docker container.
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
project="$root/samples/Ordering/Ordering.ContextSpike"
work="$(mktemp -d "${TMPDIR:-/tmp}/torpor-context-spike.XXXXXX")"
container=""

cleanup() {
  if [ -n "$container" ]; then
    docker rm --force "$container" > /dev/null 2>&1 || true
  fi

  rm -rf "$work"
}

trap cleanup EXIT

if [ -z "${TORPOR_TEST_PG:-}" ]; then
  container="$(docker run --detach --label torpor-context-spike --publish 127.0.0.1::5432 \
    --env POSTGRES_USER=torpor --env POSTGRES_PASSWORD=torpor --env POSTGRES_DB=torpor \
    postgres:18-alpine)"
fi

rm -rf "$project"/obj/Release/net10.0/*/native
dotnet publish "$project" -c Release -f net10.0 -p:PublishAot=true --use-current-runtime \
  -o "$work/aot" 2>&1 | tee "$work/publish.log"

if grep -qE "(warning|error) IL[0-9]{4}" "$work/publish.log"; then
  echo "test-context-spike: the Native AOT publish produced IL diagnostics." >&2
  exit 1
fi

if [ -n "$container" ]; then
  until docker exec "$container" pg_isready --quiet --host 127.0.0.1 --username torpor; do
    sleep 1
  done

  port="$(docker port "$container" 5432/tcp | head -n 1 | sed 's/.*://')"
  export TORPOR_TEST_PG="Host=127.0.0.1;Port=$port;Username=torpor;Password=torpor;Database=torpor"
fi

echo "--- Native AOT"
"$work/aot/Ordering.ContextSpike"

echo "--- JIT"
dotnet run --project "$project" -c Release
