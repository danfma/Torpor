#!/usr/bin/env bash
# PostToolUse hook (Edit|Write|MultiEdit): formats an edited C# file with the repository's own
# CSharpier (dotnet-tools.json, the version the pre-commit hook and CI check), never the global
# `csharpier`, whose different version reformats unrelated code. It runs from the edited file's
# own checkout, so a file in another worktree uses that worktree's tool manifest.
# A failure (a syntax error while an edit is half done, a missing tool restore) never blocks: it is
# reported to Claude as context so the next edit can fix it.
set -uo pipefail

file="$(python3 -c 'import json,sys; d=json.load(sys.stdin); print((d.get("tool_input") or {}).get("file_path") or "")')"

case "$file" in
  *.cs) ;;
  *) exit 0 ;;
esac

[ -f "$file" ] || exit 0

root="$(git -C "$(dirname "$file")" rev-parse --show-toplevel 2>/dev/null)" || exit 0
[ -f "$root/dotnet-tools.json" ] || [ -f "$root/.config/dotnet-tools.json" ] || exit 0

if output="$(cd "$root" && dotnet csharpier format "$file" 2>&1)"; then
  exit 0
fi

python3 - "$file" "$output" <<'PY'
import json, sys
file, output = sys.argv[1], sys.argv[2]
print(json.dumps({
    "hookSpecificOutput": {
        "hookEventName": "PostToolUse",
        "additionalContext": f"dotnet csharpier could not format {file} (left unformatted):\n{output[-1500:]}",
    }
}))
PY
exit 0
