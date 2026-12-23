#!/usr/bin/env bash
# Regression tests for the Markdown corners of scripts/lib/release-notes.awk, which copies the
# breaking section of a PR body into the release notes.
# shellcheck disable=SC2016 # backticks in single quotes are the text under test
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
failures=0

# Reads the body from stdin.
extract() {
  cat > "$work/body"
  awk -v mode=extract -f "$root/scripts/lib/release-notes.awk" "$work/body" "$work/body" \
    > "$work/text" 2> "$work/signals"
}

pass() { echo "ok   $1"; }

fail() {
  echo "FAIL $1"
  failures=$((failures + 1))
}

# The whole extracted text.
is() {
  if [ "$(cat "$work/text")" = "$2" ]; then pass "$1"; else fail "$1 -> [$(cat "$work/text")]"; fi
}

cut() {
  local actual=no

  if grep -qx truncated "$work/signals"; then
    actual=yes
  fi

  if [ "$actual" = "$2" ]; then pass "$1"; else fail "$1 -> reported as cut: $actual"; fi
}

extract <<'BODY'
## Breaking
The parser rejects <!-- in text.
Call Migrate() first.

## Verification
<!-- template hint -->
secret
BODY
is "a stray comment opener does not pair with a later comment" \
  'The parser rejects &lt;!-- in text.
Call Migrate() first.'

extract <<'BODY'
## Breaking
A <!-- hidden
still hidden --> B
<!--

hidden too

-->
C
BODY
is "real comments are dropped" 'A 
 B

C'

extract <<'BODY'
## Breaking
Write:

    ```
Done.

## Verification
secret <b>
BODY
is "an indented code line opens no fence" 'Write:

    ```
Done.'

printf '## Breaking\n```make\nbuild:\n\tgo build\n```\n' | extract
is "tabs in code are kept" $'```make\nbuild:\n\tgo build\n```'

extract <<'BODY'
**Breaking:** before:

```cs
Old();
```

after:

```cs
New();
```
BODY
cut "a paragraph followed by more text is reported" yes

printf '**Breaking:** A changed.\n\nTo migrate, call B.\n' | extract
cut "a second paragraph is reported" yes

printf '**Breaking:** A changed.\n\n## Verification\ntext\n' | extract
cut "a heading after the paragraph is not a cut" no

printf '**Breaking:** A changed.\n\n**Verification:** text\n' | extract
cut "another bold label is not a cut" no

printf -- '- **Breaking:** A changed.\n- Sibling.\n' | extract
cut "a sibling list item is not a cut" no

printf '**Breaking:** A changed.\n\n- do x\n- do y\n' | extract
cut "a list after a paragraph without a colon is reported" yes

printf '**Breaking:** A changed.\n\n**To migrate**, call B.\n' | extract
cut "bold text that is no label is reported" yes

extract <<'BODY'
## Breaking
The parser rejects <!-- in text.
```html
<!-- x -->
```

## Verification
secret
BODY
is "a stray comment opener does not pair across a fence" \
  $'The parser rejects &lt;!-- in text.\n```html\n<!-- x -->\n```'

extract <<'BODY'
## Breaking
- rejects <!-- now
- Call Migrate()
- rejects --> too
BODY
is "a stray comment opener does not pair with another list item" \
  $'- rejects &lt;!-- now\n- Call Migrate()\n- rejects --> too'

printf '## Breaking\n- use ` alone\n- now `List<T>` is\n' | extract
is "an unpaired backtick does not reach the next list item" $'- use ` alone\n- now `List<T>` is'

printf '**Breaking:** Foo is gone.\n\n**Migration:** call Bar.\n' | extract
cut "a migration label after the paragraph is reported" yes

if [ "$failures" -gt 0 ]; then
  echo "$failures extraction test(s) failed"
  exit 1
fi

echo "All extraction tests passed"
