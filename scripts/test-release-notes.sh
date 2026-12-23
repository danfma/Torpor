#!/usr/bin/env bash
# Regression tests for scripts/release-notes.sh and cliff.toml, run against a throw-away git
# repository with a stub `gh`, so that they need no network. They need git-cliff on the PATH
# (scripts/install-git-cliff.sh).
# shellcheck disable=SC2016 # backticks and $() in single quotes are the text under test
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"

if ! command -v git-cliff > /dev/null; then
  echo "git-cliff is not on the PATH; run scripts/install-git-cliff.sh <directory>" >&2
  exit 1
fi

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
failures=0

export GITHUB_REPOSITORY="acme/widget"
export BODIES="$work/bodies"
export RELEASE_NOTES_WARNINGS="$work/warnings"
mkdir -p "$BODIES" "$work/bin" "$work/repo"

# Answers `gh api repos/acme/widget/pulls/<number> --jq ...` from $BODIES/<number>.
cat > "$work/bin/gh" <<'STUB'
#!/usr/bin/env bash
number="${2##*/}"

if [ -e "$BODIES/$number.error" ]; then
  echo "gh: Server Error (HTTP 500)" >&2
  exit 1
fi

if [ ! -e "$BODIES/$number" ]; then
  echo "gh: Not Found (HTTP 404)" >&2
  exit 1
fi

cat "$BODIES/$number"
STUB
chmod +x "$work/bin/gh"
export PATH="$work/bin:$PATH"

pass() { echo "ok   $1"; }

fail() {
  echo "FAIL $1"
  failures=$((failures + 1))
}

has() {
  if grep -qF -- "$2" "$work/notes"; then pass "$1"; else fail "$1 -> missing [$2]"; fi
}

lacks() {
  if grep -qF -- "$2" "$work/notes"; then fail "$1 -> unexpected [$2]"; else pass "$1"; fi
}

line() {
  if grep -qxF -- "$2" "$work/notes"; then pass "$1"; else fail "$1 -> no line [$2]"; fi
}

warns() {
  if grep -qF -- "$2" "$RELEASE_NOTES_WARNINGS"; then pass "$1"; else fail "$1 -> no warning [$2]"; fi
}

notes() {
  : > "$RELEASE_NOTES_WARNINGS"

  if ! "$root/scripts/release-notes.sh" "$@" > "$work/notes" 2> "$work/errors"; then
    fail "release-notes.sh $* exited non-zero: $(cat "$work/errors")"
  fi
}

# The script exits non-zero and says why.
stops() {
  local description="$1" message="$2"
  shift 2

  if ! "$root/scripts/release-notes.sh" "$@" > /dev/null 2> "$work/errors" && grep -qF -- "$message" "$work/errors"; then
    pass "$description"
  else
    fail "$description"
  fi
}

commit() { git commit -q --allow-empty -m "$1"; }

body() { cat > "$BODIES/$1"; }

cd "$work/repo"
git init -q -b main
git config user.email test@example.com
git config user.name test
git config commit.gpgsign false
git config tag.gpgsign false
commit "chore: init"

# --- grouping ---------------------------------------------------------------------------------
commit "docs: explain sessions (#1)"
commit "perf(flush): allocate less (#2)"
commit "fix(sql): quote aliases (#3)"
commit "feat(sessions): load composite references (#96) (#4)"

for subject in "docs(adr): propose 1" "perf(benchmarks): measure" "build: pin" "ci: cache" \
  "chore: tidy" "test: cover" "refactor: split" "style: format" "Update readme"; do
  commit "$subject (#5)"
done

notes 0.1.0-alpha.1
headings="$(grep '^## ' "$work/notes" | tr '\n' '|')"

if [ "$headings" = "## ✨ Features|## 🐛 Fixes|## ⚡ Performance|## 📚 Documentation|" ]; then
  pass "group order"
else
  fail "group order -> $headings"
fi

line "PR linked once, issue number left alone" \
  "- **sessions:** Load composite references (#96) ([#4](https://github.com/acme/widget/pull/4))"
lacks "issue number is not linked as a PR" "pull/96"
lacks "omitted types" "Propose 1"
lacks "benchmarks are omitted" "Measure"
line "omitted count" "_10 other changes are not listed._"
line "full history link without a previous tag" \
  "**Full changelog:** https://github.com/acme/widget/commits/v0.1.0-alpha.1"
git tag v0.1.0-alpha.1

# --- breaking changes -------------------------------------------------------------------------
commit "feat(api)!: drop the old overload (#10)"
commit "refactor!: rename the interface (#11)"
commit "docs(adr)!: change a decision (#12)"
commit "feat!: read projections (#13)"
commit "fix!: nothing to say (#14)"
commit "fix!: no pull request"
commit "fix!: an issue only (#404)"
commit "feat!: subheading (#15)"
commit "feat!: fence (#16)"
commit "feat!: tag (#17)"
commit "feat!: comment (#18)"
commit "feat!: mention (#19)"
commit "feat!: long (#20)"
commit "feat!: colon (#21)"
commit "feat!: backtick around a tag (#23)"
commit "feat!: heading in a list (#24)"
commit "feat!: two sections (#25)"
commit "fix: bind \`id = @id\` in SQL (#26)"
commit "fix: stray \` before <details> for @hubot (#27)"
commit "feat!: two paragraphs (#28)"
commit "feat!: underline in a list (#29)"
commit "feat!: mention after an underscore (#30)"
commit "fix: support *@baz* (#31)"
commit "feat!: numbered heading (#37)"
commit "feat!: tilde fence (#32)"
commit "feat!: doubled backtick (#33)"
commit "feat!: comment end (#35)"
commit "feat!: mention against code (#36)"
commit "revert: drop the footer (#34)"
commit 'Revert \"feat: old work (#37)\"'
commit "feat!: Reference<T> for @octocat and \`Query<T>()\` (#22)"
commit "chore: footer only

BREAKING CHANGE: the footer counts"

body 10 <<'BODY'
## Summary
Not for the notes.

## Breaking Change
Call `New<T>()` instead of `Old()`, mail a@b.com.

## Verification
Not for the notes either.
BODY
printf '### BREAKING\r\n\r\nRename `IOld` to `INew`.\r\n## Next\r\nnot copied\r\n' | body 11
printf 'Intro.\n\n**Breaking:** the decision\nchanged.\n\nTrailing paragraph.\n' | body 12
printf -- '- A feature.\n- **Breaking:** the members changed.\n  Update handwritten ones.\n- Another feature.\n' | body 13
printf '## Summary\nBreaking news: none.\n' | body 14
printf '## Breaking\ntext\n### Sub\nmore\n' | body 15
printf '## Breaking\n- ```cs\n  New();\n  ```\n' | body 16
printf '## Breaking\nA <details> tag.\n' | body 17
printf '## Breaking\ntext <!-- hidden\n' | body 18
printf '## Breaking\nAsk @octocat.\n' | body 19
{ echo "## Breaking"; head -c 1600 /dev/zero | tr '\0' 'a'; echo; } | body 20
printf '**Breaking:** do this:\n\n- step\n' | body 21
printf '## Breaking\nPlain.\n' | body 22
printf '## Breaking\nUse \\`<details>\\` now.\n' | body 23
printf '## Breaking\n- ## Big\n' | body 24
printf '## Breaking API\nOne.\n## Breaking behaviour\nTwo.\n' | body 25
printf '**Breaking:** one.\n\n**Breaking:** two.\n' | body 28
printf '## Breaking\n1.  Big\n    ===\n' | body 29
printf '## Breaking\n1) ## Big\n' | body 37
printf '## Breaking\nAsk _@octocat_ now.\n' | body 30
printf '## Breaking\n~~~\nNew();\n~~~\n' | body 32
printf '## Breaking\nUse ``a`` now.\n' | body 33
printf '## Breaking\nhidden -->\n' | body 35
printf '## Breaking\nby`x`@octocat\n' | body 36

notes 0.2.0-alpha.1
line "a section, at any case of Breaking Change" '  Call `New<T>()` instead of `Old()`, mail a@b.com.'
lacks "other sections are left out" "Not for the notes"
line "a section of another level, with CRLF" '  Rename `IOld` to `INew`.'
lacks "it ends at a higher heading" "not copied"
line "a Breaking paragraph" "  the decision"
line "the paragraph goes on" "  changed."
lacks "it ends at the blank line" "Trailing paragraph"
line "a Breaking list item" "    Update handwritten ones."
lacks "it ends at the next item" "Another feature"

refused() {
  local entry="([#$2](https://github.com/acme/widget/pull/$2))"

  if [ "$(grep -F -A2 -- "$entry" "$work/notes" | tail -n 1)" = "  See the pull request for the migration." ]; then
    pass "$1"
  else
    fail "$1"
  fi

  warns "$1 is warned" "pull/$2"
}

refused "a section with a heading is not copied" 15
refused "a code fence is not copied" 16
refused "an HTML tag is not copied" 17
refused "an HTML comment is not copied" 18
refused "a mention is not copied" 19
refused "a long section is not copied" 20
refused "a paragraph that ends in a colon is not copied" 21
refused "a backtick outside a code span is not copied" 23
refused "a heading in a list is not copied" 24
refused "a second section is not copied" 25
refused "a second paragraph label is not copied" 28
refused "an underlined heading in a list is not copied" 29
refused "a mention after an underscore is not copied" 30
refused "a tilde fence is not copied" 32
refused "a doubled backtick is not copied" 33
refused "the end of a comment is not copied" 35
refused "a mention against a code span is not copied" 36
refused "a heading in a numbered list is not copied" 37
warns "a revert as GitHub writes it" "old work"
has "a mention after punctuation in a title is quoted" 'Support *`@baz`*'
has "a mention inside code in a title is left alone" 'Bind `id = @id` in SQL'
has "a stray backtick hides nothing in a title" 'Stray  before &lt;details> for `@hubot`'
warns "missing text" "#14 has no breaking section"
warns "missing PR number" "No pull request"
warns "number that is not a PR" "#404 could not be read"
warns "a revert in the range" "drop the footer"
has "a title is escaped and mentions nobody, except in code" 'Reference&lt;T> for `@octocat` and `Query<T>()`'
line "breaking docs(adr) is listed" \
  "- **adr:** Change a decision ([#12](https://github.com/acme/widget/pull/12))"
line "breaking refactor is listed" "- Rename the interface ([#11](https://github.com/acme/widget/pull/11))"
has "a BREAKING CHANGE footer marks the commit as breaking" "Footer only"

if [ "$(grep -m1 '^## ' "$work/notes")" = "## ⚠️ Breaking changes" ]; then
  pass "breaking is the first group"
else
  fail "breaking is the first group"
fi

git tag v0.2.0-alpha.1

# A failed request is not the same as a PR without text.
touch "$BODIES/10.error"

stops "a failed request stops the script" "cannot read PR #10" v0.1.0-alpha.1 v0.2.0-alpha.1 0.2.0-alpha.1

rm "$BODIES/10.error"

# --- ranges -----------------------------------------------------------------------------------
commit "feat: second alpha work (#20)"
notes 0.2.0-alpha.2
has "pre-release lists the work since the last tag" "Second alpha work"
lacks "pre-release stops at the last tag" "Drop the old overload"
line "compare link" \
  "**Full changelog:** https://github.com/acme/widget/compare/v0.2.0-alpha.1...v0.2.0-alpha.2"

git tag v0.2.0-alpha.2
notes 0.2.0-alpha.2
has "resumed pre-release ignores its own tag" "Second alpha work"

notes 0.2.0
has "stable without an earlier stable lists the whole history" "Explain sessions"
has "stable includes the last alpha" "Second alpha work"

# Pre-release tags do not split a stable release.
if [ "$(grep -c '^## ✨ Features' "$work/notes")" = 1 ]; then
  pass "a stable release has each group once"
else
  fail "a stable release has each group once"
fi
line "stable full history link" "**Full changelog:** https://github.com/acme/widget/commits/v0.2.0"

git tag v0.2.0
commit "fix: after stable (#21)"
git tag v0.2.1-alpha.1
commit "fix: more (#22)"
notes 0.2.1
has "stable starts at the last stable tag" "After stable"
lacks "stable does not repeat the previous stable" "Second alpha work"
line "stable compare link" "**Full changelog:** https://github.com/acme/widget/compare/v0.2.0...v0.2.1"

git tag v0.2.1
notes 0.2.1
has "resumed stable ignores its own tag" "After stable"

# --- published range --------------------------------------------------------------------------
notes v0.2.0-alpha.1 v0.2.0-alpha.2 0.2.0-alpha.2
has "published range" "Second alpha work"

mkdir sub
cd sub
notes v0.2.0-alpha.1 v0.2.0-alpha.2 0.2.0-alpha.2
has "run from a subdirectory" "Second alpha work"
cd ..
lacks "published range ends at the ref" "After stable"

notes "" v0.1.0-alpha.1 0.1.0-alpha.1
has "published whole history" "Explain sessions"
lacks "published whole history ends at the ref" "Second alpha work"

# --- nothing to show --------------------------------------------------------------------------
commit "ci: faster (#30)"
notes 0.2.2-alpha.1
line "no user-visible change" "No user-visible changes."
line "one omitted change" "_1 other change is not listed._"
git tag v0.2.2-alpha.1
notes v0.2.2-alpha.1 v0.2.2-alpha.1 0.2.2-alpha.1
line "empty range" "No user-visible changes."

# --- size -------------------------------------------------------------------------------------
# Notes too long for a GitHub release fail here, not after the nuget.org push.
long="$(head -c 61000 /dev/zero | tr '\0' 'b')"
commit "feat: $long (#50)"
commit "feat: $long (#51)"
stops "notes that cannot fit stop the script" "too long for a GitHub release" 0.3.0-alpha.1

if [ "$failures" -gt 0 ]; then
  echo "$failures release notes test(s) failed"
  exit 1
fi

echo "All release notes tests passed"
