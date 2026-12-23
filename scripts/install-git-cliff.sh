#!/usr/bin/env bash
# Downloads the pinned git-cliff binary into a directory, after checking its SHA-256.
# Usage: install-git-cliff.sh <directory>
# To update: change the version and both digests (the release assets list them).
set -euo pipefail

version="2.14.2"
directory="${1:?usage: install-git-cliff.sh <directory>}"

if [ "$(uname -s)" != Linux ]; then
  echo "install-git-cliff: Linux only; on macOS run: brew install git-cliff" >&2
  exit 1
fi

case "$(uname -m)" in
  x86_64)
    arch=x86_64
    sha256=24f397c733add5390fdceee3a2088588ab0d5f944ce00d34cb7029b888cf2db4
    ;;
  aarch64)
    arch=aarch64
    sha256=69e208f6e4baef3a0f9b759d5f44223aa9336b86c691072a3d0c98d35a816e69
    ;;
  *)
    echo "install-git-cliff: no pinned binary for $(uname -m)" >&2
    exit 1
    ;;
esac

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
archive="git-cliff-$version-$arch-unknown-linux-gnu.tar.gz"

curl --fail --silent --show-error --location --retry 3 --output "$work/$archive" \
  "https://github.com/orhun/git-cliff/releases/download/v$version/$archive"
echo "$sha256  $work/$archive" | sha256sum --check --quiet -
tar -xzf "$work/$archive" -C "$work"
mkdir -p "$directory"
install -m 755 "$work/git-cliff-$version/git-cliff" "$directory/git-cliff"
