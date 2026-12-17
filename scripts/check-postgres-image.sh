#!/usr/bin/env bash
# Verifies that every test suite and Native AOT script uses the exact same digest-pinned
# postgres:18-alpine image (pinned for reproducibility across CI, Testcontainers and local AOT
# runs). Run by CI (`build` job). Usage: scripts/check-postgres-image.sh
#
# To renew the digest across the repository:
#   1. Inspect the multi-arch manifest list: docker buildx imagetools inspect postgres:18-alpine
#   2. Update the digest in the three files listed below.
#   3. Re-run scripts/check-postgres-image.sh.
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
files=(
  "scripts/test-npgsql-aot.sh"
  "tests/Torpor.Npgsql.IntegrationTests/PostgresContainer.cs"
  "tests/Torpor.Reference.NHibernate/Database/ReferenceDatabase.cs"
)

expected=""
failed=0
summary=""

for rel in "${files[@]}"; do
  path="$root/$rel"
  [ -f "$path" ] || {
    echo "check-postgres-image: missing file $rel" >&2
    exit 1
  }

  matches="$(grep -oE 'postgres:18-alpine(@sha256:[0-9a-f]{64})?' "$path" || true)"
  count=0
  first=""

  while IFS= read -r item; do
    [ -n "$item" ] || continue
    count=$((count + 1))
    [ -n "$first" ] || first="$item"

    if [[ ! "$item" =~ ^postgres:18-alpine@sha256:[0-9a-f]{64}$ ]]; then
      echo "check-postgres-image: $rel contains unpinned image reference '$item'." >&2
      failed=1
    elif [ -z "$expected" ]; then
      expected="$item"
    elif [ "$item" != "$expected" ]; then
      failed=1
    fi
  done <<< "$matches"

  if [ "$count" -ne 1 ]; then
    echo "check-postgres-image: expected 1 postgres:18-alpine reference in $rel, found $count." >&2
    failed=1
  fi

  summary+="$rel -> ${first:-<none>}"$'\n'
done

if [ "$failed" -ne 0 ]; then
  {
    echo "check-postgres-image: PostgreSQL test image pins differ or are not pinned by @sha256:"
    printf '%s' "$summary"
    echo "Update all three files to the same multi-arch digest (see CONTRIBUTING.md)."
  } >&2
  exit 1
fi

echo "ok   postgres image pinned identically across ${#files[@]} files: $expected"
