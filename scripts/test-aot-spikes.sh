#!/usr/bin/env bash
# Publishes tests/Torpor.Spikes.AotAccess (ADR-0001) and tests/Torpor.Samples.Tests as Native AOT
# binaries, fails on any IL diagnostic, and runs both binaries. Shared by CI's aot-spikes job and
# scripts/test-cloud.sh. Usage: scripts/test-aot-spikes.sh
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
work="$(mktemp -d "${TMPDIR:-/tmp}/torpor-aot-spikes.XXXXXX")"

cleanup() {
  rm -rf "$work"
}

trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

# Up-to-date native intermediates let the next publish skip the Native AOT compiler, and with it
# every IL diagnostic; deleting them forces whole-program analysis every time.
publish_and_run() {
  local project="$1" name
  shift
  name="$(basename "$project")"

  rm -rf "$root/$project"/obj/Release/*/*/native

  dotnet publish "$root/$project" -c Release "$@" --use-current-runtime -o "$work/$name" 2>&1 \
    | tee "$work/$name.publish.log"

  if grep -qE "(warning|error) IL[0-9]{4}" "$work/$name.publish.log"; then
    echo "test-aot-spikes: Native AOT publish of $name produced IL diagnostics." >&2
    exit 1
  fi

  "$work/$name/$name"
}

publish_and_run "tests/Torpor.Spikes.AotAccess" -f net10.0
publish_and_run "tests/Torpor.Samples.Tests"
