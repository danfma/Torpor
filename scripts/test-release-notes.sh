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
commit "feat!: hostile body (#15)"
commit "feat!: Reference<T, TId> and \`Query<T>()\` (#16)"
commit "feat!: loose list (#17)"
commit "feat!: item with paragraphs (#18)"
commit "feat!: inline triple backticks (#19)"
commit "feat!: backtick tricks (#23)"
commit "fix!: hide <!-- everything"
commit "feat!: fence on a list marker (#25)"
commit "feat!: conventional footer in the body (#26)"
commit "feat!: comment marker after a stray backtick (#27)"
commit "feat!: heading inside a list item (#28)"
commit "feat!: fences that are not ours (#29)"
commit "feat!: \`\`\` a title that would open a fence (#30)"
commit "feat!: footer as a list item (#31)"
commit "feat!: indented fence (#32)"
commit "feat!: example after the paragraph (#33)"
commit "revert: drop the footer (#34)"
commit "feat!: comments in the section (#35)"
commit "feat!: tabs (#36)"
commit "feat!: paragraph after a colon (#24)"
commit "chore: footer only

BREAKING CHANGE: the footer counts"

body 10 <<'BODY'
## Summary
Not for the notes.

## Breaking Change
Call `New()` instead of `Old()`.

### For handwritten code
Pass a filter.

## Verification
Not for the notes either.
BODY
printf '## Breaking\r\n\r\nRename `IOld` to `INew`.\r\n' | body 11
body 12 <<'BODY'
## What it does
Things.

**Breaking:** the decision
changed.

Trailing paragraph.
BODY
body 13 <<'BODY'
- A feature.
- **Breaking:** the members of `IProjection<T>` changed.
  Update handwritten projections.
- Another feature.
BODY
body 14 <<'BODY'
## Summary
Breaking news: none.
BODY
body 15 <<'BODY'
<!-- template hint: ## Breaking -->
## Breaking
### Huge heading
text
===
<details><summary>x</summary>
$(touch pwned) `$(touch pwned)` ${{ github.token }}
::error::not a command
```sh
# a comment, not a heading
## Verification
BODY
body 16 <<'BODY'
**Breaking:** do this:

- step one
- step two

Not part of it.
<!-- never closed
BODY

printf '**Breaking:** migrate like this:\n\n- first step\n\n- second step\n\n```cs\nNew();\n\nMore();\n```\n\nAfter the list.\n' | body 17
printf -- '- **Breaking:** first paragraph.\n\n  Second paragraph.\n\n  - nested\n- Sibling item.\n' | body 18
body 19 <<'BODY'
```a``` is inline code.

## Breaking
```x``` stays inline.
## Other
not for release
BODY
body 23 <<'BODY'
## Breaking
\` <details-escaped> `

open `one
two` <details-across> `three`

``` `x
<details-false-fence>
BODY

printf '**Breaking:** do this:\n\nCall the new one\nbefore the old one.\n\nNot migration.\n' | body 24

body 25 <<'BODY'
## Breaking
- ```cs
  List<int> x;
  ```
- next <b> for @octocat, mail a@b.com, `@types/node`

- ```sh
  unclosed
- after the unclosed fence <i>

## Verification
secret section
BODY
printf 'Intro.\n\nBREAKING CHANGE: the footer in the body.\n' | body 26
body 27 <<'BODY'
## Breaking
open `one
two` and `<!--` marker

Still here.
BODY
body 28 <<'BODY'
## Breaking
- a

  ## Sub
  text under sub
BODY
body 29 <<'BODY'
**Breaking:** ```
<u>one</u>

## Breaking
<!-- x --> ```
<u>two</u>
> ~~~
<u>three</u>
BODY

printf -- '- BREAKING CHANGE: use New in the list.\n' | body 31
body 32 <<'BODY'
## Breaking
  ```cs
List<int> indented;


Two blank lines above.
  ```
Get\<T\> and https://npmjs.com/package/@types/node
BODY
printf '**Breaking:** use New.\n---\n\n```cs\nExample();\n```\n\nNot the example.\n' | body 33

body 35 <<'BODY'
## Breaking
Before <!-- inline hidden --> after.
<!--
several hidden lines
-->
The parser now rejects <!-- in text.

Call Migrate() first, see <https://example.com/a>.
BODY
printf '## Breaking\n-\t```cs\n\tvar x;\n\t```\n- next <b>\n\n## Verification\ntab secret\n' | body 36

notes 0.2.0-alpha.1
line "a comment inside a line is dropped" "  Before  after."
lacks "a comment over several lines is dropped" "several hidden lines"
has "an unclosed comment is text" "rejects &lt;!-- in text."
has "nothing after it is lost" "Call Migrate() first"
has "an autolink keeps its form" "see https://example.com/a."
has "text after a tab fence is escaped" "next &lt;b>"
lacks "a tab fence leaks no later section" "tab secret"
line "a fence on a list marker keeps its code verbatim" '  List<int> x;'
has "text after such a fence is escaped" "next &lt;b>"
has "an unclosed fence ends with its list item" "after the unclosed fence &lt;i>"
lacks "such a section still ends at the next heading" "secret section"
has "mentions are defused" "@&#8203;octocat"
has "mail addresses are left alone" "a@b.com"
has "code is left alone" '`@types/node`'
line "BREAKING CHANGE footer in a PR body" "  the footer in the body."
has "a comment marker after a stray backtick drops nothing" "Still here."
line "a heading inside a list item does not end the section" "    text under sub"

if grep -q '<u>' <<< "$(sed -n '/pull\/29)/,/^- /p' "$work/notes")"; then
  fail "only fences written by the extractor open code"
else
  pass "only fences written by the extractor open code"
fi

line "a fence after a comment is defused" '   \```'
line "a quoted fence is defused" '  > \~~~'
has "a title opens no fence" '- \``` a title that would open a fence'
line "BREAKING CHANGE as a list item" "  use New in the list."
line "an indented fence outside a list keeps its code" "  List<int> indented;"

if [[ "$(cat "$work/notes")" == *$'indented;\n\n\n  Two blank'* ]]; then
  pass "blank lines in code are kept"
else
  fail "blank lines in code are kept"
fi

has "an escaped bracket is not escaped twice" 'Get&lt;T\>'
has "a URL keeps its at sign" "https://npmjs.com/package/@types/node"
line "a code block right after the paragraph belongs to it" "  Example();"
lacks "text after that block does not" "Not the example."
lacks "no setext heading from a paragraph" "  ---"
warns "a revert in the range" "drop the footer"
line "a paragraph after a colon is kept whole" "  before the old one."
lacks "a paragraph after a colon ends at the blank line" "Not migration."
line "loose list keeps every item" "  - second step"
line "code block after a list" "  More();"
lacks "loose list ends at unindented text" "After the list."
line "second paragraph of a list item" "  Second paragraph."
line "nested list of a list item" "  - nested"
lacks "item ends at its sibling" "Sibling item"
line "triple backticks inline are not a fence" '  ```x``` stays inline.'
lacks "the section still ends at the next heading" "not for release"
has "escaped backtick opens no code span" "&lt;details-escaped>"
has "code span across lines hides no HTML" "&lt;details-across>"
has "backtick fence with a backtick in its first line is not one" "&lt;details-false-fence>"

if grep -qF '<!--' "$RELEASE_NOTES_WARNINGS"; then
  fail "warnings escape the subject"
else
  pass "warnings escape the subject"
fi

line "breaking first" "## ⚠️ Breaking changes"

if [ "$(grep -m1 '^## ' "$work/notes")" = "## ⚠️ Breaking changes" ]; then
  pass "breaking is the first group"
else
  fail "breaking is the first group"
fi

line "'## Breaking Change' section" '  Call `New()` instead of `Old()`.'
line "subheading of the section is kept as bold" "  **For handwritten code**"
line "text under the subheading" "  Pass a filter."
lacks "other sections are left out" "Not for the notes"
line "'## Breaking' section with CRLF" '  Rename `IOld` to `INew`.'
line "'**Breaking:**' paragraph" "  the decision"
line "paragraph continues" "  changed."
lacks "paragraph ends at the blank line" "Trailing paragraph"
line "breaking list item" '  the members of `IProjection<T>` changed.'
line "list item continuation" "  Update handwritten projections."
lacks "list item ends at the next item" "Another feature"
line "list after a colon" "  - step two"
lacks "list after a colon ends" "Not part of it"
line "breaking docs(adr) is listed" \
  "- **adr:** Change a decision ([#12](https://github.com/acme/widget/pull/12))"
line "breaking refactor is listed" "- Rename the interface ([#11](https://github.com/acme/widget/pull/11))"
has "a BREAKING CHANGE footer counts" "Footer only"
warns "missing text" "#14 has no breaking section"
warns "missing PR number" "No pull request"
warns "number that is not a PR" "#404 could not be read"
line "body heading is demoted" "  **Huge heading**"
lacks "setext underline is dropped" "==="
line "raw HTML is escaped" "  &lt;details>&lt;summary>x&lt;/summary>"
lacks "HTML comments are dropped" "template hint"
line "code in a fence is verbatim" "  ## Verification"
line "shell text is literal" '  $(touch pwned) `$(touch pwned)` ${{ github.token }}'

if [ -e pwned ]; then fail "body was executed"; else pass "body is not executed"; fi

if [ "$(sed -n '/pull\/15)/,/pull\/16)/p' "$work/notes" | grep -c '^  ```')" = 2 ]; then
  pass "open fence is closed"
else
  fail "open fence is closed"
fi

line "title HTML is escaped outside code" \
  '- Reference&lt;T, TId> and `Query<T>()` ([#16](https://github.com/acme/widget/pull/16))'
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
commit "feat!: huge (#40)"
{
  echo "## Breaking"
  head -c 130000 /dev/zero | tr '\0' 'a'
} > "$BODIES/40"
notes 0.3.0-alpha.1
lacks "oversized notes drop the migration text" "aaaaaaaaaa"
warns "oversized notes" "too long"


# A list too long even without migration texts fails here, not after the nuget.org push.
git tag v0.3.0-alpha.1
long="$(head -c 61000 /dev/zero | tr '\0' 'b')"
commit "feat: $long (#50)"
commit "feat: $long (#51)"

stops "notes that cannot fit stop the script" "too long for a GitHub release" 0.3.0-alpha.2

if [ "$failures" -gt 0 ]; then
  echo "$failures release notes test(s) failed"
  exit 1
fi

echo "All release notes tests passed"
