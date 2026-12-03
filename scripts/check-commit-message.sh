#!/bin/sh
# Validates that a commit subject follows Conventional Commits, which GitVersion.yml relies on to
# calculate the next version. Usage: check-commit-message.sh "<subject>"
subject="$1"
pattern='^(build|chore|ci|docs|feat|fix|perf|refactor|revert|style|test)(\([a-zA-Z0-9 ,/_.-]+\))?!?: .+'

case "$subject" in
  "Merge "* | "Revert \""* | "fixup! "* | "squash! "* | "amend! "*)
    exit 0
    ;;
esac

if printf '%s\n' "$subject" | grep -Eq "$pattern"; then
  exit 0
fi

echo "Invalid commit subject: \"$subject\"" >&2
echo "Expected Conventional Commits: <type>[(scope)][!]: <description>" >&2
echo "Types: build chore ci docs feat fix perf refactor revert style test" >&2
echo "Examples: \"feat(session): add Get<TEntity, TId>\", \"fix!: drop legacy converter\"" >&2
exit 1
