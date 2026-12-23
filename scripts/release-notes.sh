#!/usr/bin/env bash
# Writes the release notes of a version to stdout, from the commit subjects (cliff.toml) and the
# breaking sections of the PR bodies.
# Usage: release-notes.sh <version>                            a release of HEAD; v<version> may
#                                                              or may not exist yet
#        release-notes.sh <from-tag> <to-ref> <version>        a published range; an empty
#                                                              <from-tag> means the whole history
# Needs git-cliff (scripts/install-git-cliff.sh) and an authenticated gh. Warnings go to stderr
# and, when RELEASE_NOTES_WARNINGS names a file, to that file as a Markdown list.
set -euo pipefail

usage="usage: release-notes.sh <version> | <from-tag> <to-ref> <version>"
root="$(cd "$(dirname "$0")/.." && pwd)"

# A GitHub release body holds 125,000 characters. Longer notes would only fail when the release is
# created, after the nuget.org push.
limit=120000

fail() {
  echo "::error::$1" >&2
  exit 1
}

warn() {
  echo "::warning::$1" >&2

  if [ -n "${RELEASE_NOTES_WARNINGS:-}" ]; then
    echo "- $1" >> "$RELEASE_NOTES_WARNINGS"
  fi
}

case $# in
  1)
    version="$1"
    to=HEAD
    ;;
  3)
    from="$1"
    to="$2"
    version="$3"
    ;;
  *)
    fail "$usage"
    ;;
esac

[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.]+)?$ ]] || fail "'$version' is not a version"
to_sha="$(git rev-parse --verify --quiet "$to^{commit}")" || fail "unknown ref '$to'"

# The previous release: for a pre-release, the last v* tag reachable; for a stable release, the
# last stable one. The tag of this version is already on HEAD in a resumed run, so it is skipped.
if [ $# -eq 1 ]; then
  exclude=(--exclude "v$version")

  if [[ "$version" != *-* ]]; then
    exclude+=(--exclude '*-*')
  fi

  from="$(git describe --tags --abbrev=0 --match 'v[0-9]*' "${exclude[@]}" "$to_sha" 2> /dev/null || true)"
fi

if [ -n "$from" ]; then
  git rev-parse --verify --quiet "$from^{commit}" > /dev/null || fail "unknown tag '$from'"
fi

repository="${GITHUB_REPOSITORY:-}"

if [ -z "$repository" ]; then
  repository="$(git remote get-url origin | sed -E 's#\.git$##; s#^.*github\.com[:/]##')"
fi

url="https://github.com/$repository"
# git-cliff lists only the commits that touch the current directory.
cd "$(git rev-parse --show-toplevel)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

# No tag splits the range: a stable release spans several pre-release tags.
cliff=(git-cliff --config "$root/cliff.toml" --offline --tag-pattern '^$')

if [ -n "$from" ]; then
  "${cliff[@]}" "$from..$to_sha" > "$work/grouped"
elif [ "$to_sha" = "$(git rev-parse HEAD)" ]; then
  "${cliff[@]}" > "$work/grouped"
else
  # git-cliff reads the whole history only from HEAD.
  git clone --quiet --shared --no-checkout "$(git rev-parse --git-common-dir)" "$work/clone"
  git -C "$work/clone" update-ref --no-deref HEAD "$to_sha"
  "${cliff[@]}" --repository "$work/clone" > "$work/grouped"
fi

escape() {
  printf '%s\n' "$1" | awk -v mode=escape -f "$root/scripts/lib/release-notes.awk"
}

# Writes the migration text of a breaking change, indented under its entry.
migration() {
  local number="$1" subject="$2" text

  if [ -z "$number" ]; then
    warn "Breaking change without a PR number: $(escape "$subject")"
    return
  fi

  if [ ! -e "$work/body-$number" ]; then
    if ! gh api "repos/$repository/pulls/$number" --jq '.body // ""' \
      > "$work/body-$number" 2> "$work/gh-error"; then
      grep -q 'HTTP 404' "$work/gh-error" || fail "cannot read PR #$number: $(cat "$work/gh-error")"
      rm "$work/body-$number"
      warn "PR #$number could not be read (not found): the notes do not say how to migrate"
      return
    fi
  fi

  text="$(awk -v mode=extract -f "$root/scripts/lib/release-notes.awk" \
    "$work/body-$number" "$work/body-$number" 2> "$work/signals")"

  if grep -qx truncated "$work/signals"; then
    warn "PR #$number: only the start of its **Breaking:** text was copied; use a ## Breaking section"
  fi

  if [ -z "$text" ]; then
    warn "PR #$number has no breaking section (## Breaking): the notes do not say how to migrate"
    return
  fi

  printf '\n'
  printf '%s\n' "$text" | sed 's/^./  &/'
}

render() {
  local with_migration="$1" line subject number breaking=false listed=0 total=0 omitted

  while IFS= read -r line || [ -n "$line" ]; do
    case "$line" in
      "## "*)
        breaking=false
        printf '\n%s\n\n' "$line"
        ;;
      "@breaking")
        breaking=true
        ;;
      "- "*)
        listed=$((listed + 1))
        subject="${line#- }"
        number=""

        # Only the number at the end is the PR; an earlier "(#N)" is an issue.
        if [[ "$subject" =~ ^(.*)\ \(#([0-9]+)\)$ ]]; then
          number="${BASH_REMATCH[2]}"
          echo "- $(escape "${BASH_REMATCH[1]}") ([#$number]($url/pull/$number))"
        else
          echo "- $(escape "$subject")"
        fi

        if [ "$breaking" = true ] && [ "$with_migration" = true ]; then
          migration "$number" "$subject"
        fi
        ;;
      "@total "*)
        total="${line//[^0-9]/}"
        ;;
    esac
  done < "$work/grouped"

  if [ "$listed" -eq 0 ]; then
    printf '\nNo user-visible changes.\n'
  fi

  omitted=$((total - listed))

  if [ "$omitted" -eq 1 ]; then
    printf '\n_1 other change is not listed._\n'
  elif [ "$omitted" -gt 1 ]; then
    printf '\n_%s other changes are not listed._\n' "$omitted"
  fi

  if [ -n "$from" ]; then
    printf '\n**Full changelog:** %s/compare/%s...v%s\n' "$url" "$from" "$version"
  else
    printf '\n**Full changelog:** %s/commits/v%s\n' "$url" "$version"
  fi
}

# A revert is only counted, so what it undid may still be listed.
while IFS= read -r subject; do
  warn "The range has a revert, check that the notes do not announce what it undid: $(escape "$subject")"
done < <(git log --format=%s "${from:+$from..}$to_sha" | grep -E '^([Rr]evert[(!: ])' || true)

render true > "$work/notes"

if [ "$(wc -c < "$work/notes")" -gt "$limit" ]; then
  warn "The notes were too long for a GitHub release: the migration texts were left out"
  render false > "$work/notes"
fi

[ "$(wc -c < "$work/notes")" -le "$limit" ] || fail "the notes are too long for a GitHub release"

# The first line of the notes is not blank.
sed '1{/^$/d}' "$work/notes"
