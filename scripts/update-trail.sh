#!/bin/sh
# Refreshes the local Trail code map (.trail/cache) after git changed the working tree. Called by
# the post-checkout, post-merge and post-rewrite hooks. Trail is optional: without it this does nothing,
# and a failed refresh only warns, so it never fails the git command. HUSKY=0 skips it.
if [ "${HUSKY:-}" = "0" ] || [ "${HUSKY:-}" = "false" ] || [ "${CI:-}" = "true" ]; then
  exit 0
fi

command -v trail >/dev/null 2>&1 || exit 0

root="$(git rev-parse --show-toplevel)" || exit 0
cd "$root" || exit 0

# Git exports GIT_DIR and friends to hooks; they would redirect the git commands Trail runs.
unset $(git rev-parse --local-env-vars)

trail build --no-gitignore --no-ignore >/dev/null 2>&1 </dev/null ||
  echo "trail: could not refresh the code map; run 'trail build --no-gitignore --no-ignore'" >&2

exit 0
