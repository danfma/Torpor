#!/usr/bin/env bash
# Calculates the release version for a channel and enforces the release guards.
# Usage: release-version.sh <alpha|beta|rc|stable>
# Prints "version=<semver>" and "resume=<true|false>" (GITHUB_OUTPUT format) on success.
#   resume=true  -> v<version> already points to HEAD (a previous run tagged it but did not finish).
# Fails when:
#   - v<version> exists on another commit;
#   - the channel would go backwards for the same core version (e.g. alpha after beta).
set -euo pipefail

channel="${1:?usage: release-version.sh <alpha|beta|rc|stable>}"

# Keep in sync with the channel options in .github/workflows/release.yml.
rank() {
  case "$1" in
    alpha) echo 1 ;;
    beta) echo 2 ;;
    rc) echo 3 ;;
    stable) echo 4 ;;
    *) return 1 ;;
  esac
}

if ! requested_rank="$(rank "$channel")"; then
  echo "::error::Unknown channel '$channel' (expected alpha, beta, rc or stable)" >&2
  exit 1
fi
gitversion=(dotnet gitversion --no-cache --no-fetch)

if [ "$channel" = "stable" ]; then
  version="$("${gitversion[@]}" -v MajorMinorPatch)"
else
  version="$("${gitversion[@]}" -v SemVer --override-config "calculation.branches.main.label=$channel")"
fi

core="${version%%-*}"

for tag in $(git tag --list "v$core" "v$core-*"); do
  label="${tag#"v$core"}"
  label="${label#-}"
  label="${label%%.*}"

  if ! existing_rank="$(rank "${label:-stable}")"; then
    echo "::error::Tag $tag has an unknown pre-release label '$label'" >&2
    exit 1
  fi

  if [ "$existing_rank" -gt "$requested_rank" ]; then
    echo "::error::$tag already exists; releasing '$channel' for $core would go backwards" >&2
    exit 1
  fi
done

resume=false

if git rev-parse -q --verify "refs/tags/v$version" > /dev/null; then
  if [ "$(git rev-parse "v$version^{commit}")" != "$(git rev-parse HEAD)" ]; then
    echo "::error::v$version already exists on another commit" >&2
    exit 1
  fi

  resume=true
fi

echo "version=$version"
echo "resume=$resume"
