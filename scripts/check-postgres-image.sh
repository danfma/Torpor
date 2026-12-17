#!/usr/bin/env bash
# Scans the repository (excluding docs/, BenchmarkDotNet.Artifacts/, TestResults/, plans/ and *.md)
# for `postgres:` image references and verifies that every test/CI image is pinned by `@sha256:` to
# the exact same digest (reproducibility across CI, Testcontainers and local AOT runs). Only
# scripts/run-benchmarks.sh and scripts/measure-startup.sh are allowed to carry `postgres:17-alpine`
# so benchmark runs compare directly against earlier benchmark notes. Run by CI (`build` job).
# Usage: scripts/check-postgres-image.sh
#
# To renew the pinned PostgreSQL test image digest across the repository:
#   1. Inspect the multi-arch manifest list: docker buildx imagetools inspect postgres:18-alpine
#   2. Update the digest identically in every test/AOT file referencing it (currently
#      scripts/test-npgsql-aot.sh, tests/Torpor.Npgsql.IntegrationTests/PostgresContainer.cs, and
#      tests/Torpor.Reference.NHibernate/Database/ReferenceDatabase.cs).
#   3. Run scripts/check-postgres-image.sh to confirm zero drift.
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
expected=""
pinned_files=0
failed=0
summary=""

strip_comments() {
  local rel="$1" path="$2"

  case "$rel" in
    *.cs)
      # Drop standalone // lines and trailing // comments (image refs carry no //).
      sed -E 's|^[[:space:]]*//.*||; s|[[:space:]]+//.*||' "$path"
      ;;
    *.sh | *.yml | *.yaml)
      sed -E 's/^[[:space:]]*#.*//; s/[[:space:]]+#.*//' "$path"
      ;;
    *)
      cat "$path"
      ;;
  esac
}

while IFS= read -r -d '' rel; do
  case "$rel" in
    docs/* | BenchmarkDotNet.Artifacts/* | TestResults/* | plans/* | *.md | scripts/check-postgres-image.sh)
      continue
      ;;
  esac

  path="$root/$rel"
  [ -f "$path" ] || continue

  content="$(strip_comments "$rel" "$path")"
  matches="$(grep -oE 'postgres:[A-Za-z0-9._-]+(@sha256:[0-9a-f]{64})?' <<< "$content" || true)"
  [ -n "$matches" ] || continue

  file_matched=0
  while IFS= read -r item; do
    [ -n "$item" ] || continue

    if [ "$item" = "postgres:17-alpine" ] \
      && { [ "$rel" = "scripts/run-benchmarks.sh" ] || [ "$rel" = "scripts/measure-startup.sh" ]; }; then
      continue
    fi

    file_matched=1

    if [[ ! "$item" =~ ^postgres:[^@]+@sha256:[0-9a-f]{64}$ ]]; then
      echo "check-postgres-image: $rel contains unpinned PostgreSQL image '$item'." >&2
      failed=1
    elif [ -z "$expected" ]; then
      expected="$item"
    elif [ "$item" != "$expected" ]; then
      failed=1
    fi

    summary+="$rel -> $item"$'\n'
  done <<< "$matches"

  if [ "$file_matched" = 1 ]; then
    pinned_files=$((pinned_files + 1))
  fi
done < <(git -C "$root" ls-files -z)

if [ "$pinned_files" -eq 0 ] || [ -z "$expected" ]; then
  echo "check-postgres-image: no pinned PostgreSQL test image found in the repository." >&2
  exit 1
fi

if [ "$failed" -ne 0 ]; then
  {
    echo "check-postgres-image: PostgreSQL image references differ or are missing @sha256 pins:"
    printf '%s' "$summary"
    echo "See CONTRIBUTING.md (\"Pinned sandbox and test dependencies\") to align or renew them."
  } >&2
  exit 1
fi

echo "ok   postgres test image pinned identically across $pinned_files files: $expected"
