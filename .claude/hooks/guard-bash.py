#!/usr/bin/env python3
"""PreToolUse hook (Bash): stops commands this repository's owner ruled out.

- `git add -A` / `--all` / `.` / `:/` at any level: asks (stage named paths instead; never stage a
  worktree root wholesale).
- `git push` with `--force`, `-f`, `--force-with-lease` or a `+refspec`: asks (use
  `gh pr update-branch` instead).
- `csharpier` run directly instead of `dotnet csharpier`: denied (the global binary is another
  version and reformats unrelated files).
- `scripts/run-benchmarks-cloud.sh`: asks (it spends the owner's cloud credits; local A/B is the
  default).

Anything else passes untouched. The parsing is deliberately simple: it splits the command on shell
separators and inspects each simple command's words.
"""

import json
import os
import re
import shlex
import sys


def segments(command):
    # Splits on ; & | newlines and command substitutions; good enough for a guard.
    for part in re.split(r"(?:\|\||&&|[;&|\n]|\$\(|`)", command):
        part = part.strip().lstrip("(").strip()
        if part:
            yield part


def words(segment):
    try:
        tokens = shlex.split(segment, posix=True)
    except ValueError:
        tokens = segment.split()
    # Drops leading environment assignments (FOO=bar cmd ...) and common wrappers.
    while tokens and (re.match(r"^[A-Za-z_][A-Za-z0-9_]*=", tokens[0]) or tokens[0] in ("sudo", "command", "exec", "time", "noglob", "rtk")):
        tokens = tokens[1:]
    return tokens


def git_subcommand(tokens):
    if not tokens or os.path.basename(tokens[0]) != "git":
        return None, []
    index = 1
    while index < len(tokens) and tokens[index].startswith("-"):
        # Options that take a value: -C <path>, -c <name=value>, --git-dir <dir>, --work-tree <dir>.
        if tokens[index] in ("-C", "-c", "--git-dir", "--work-tree", "--namespace"):
            index += 1
        index += 1
    if index >= len(tokens):
        return None, []
    return tokens[index], tokens[index + 1:]


def verdict(command):
    if "run-benchmarks-cloud.sh" in command:
        return "ask", "scripts/run-benchmarks-cloud.sh spends the owner's cloud credits; the default is a local interleaved A/B. Run it only if the owner asked for the cloud run."

    for segment in segments(command):
        tokens = words(segment)
        if not tokens:
            continue

        if os.path.basename(tokens[0]) == "csharpier":
            return "deny", "Use the repository's tool: `dotnet csharpier format <paths>` / `dotnet csharpier check .` (dotnet-tools.json). The global `csharpier` is another version and reformats unrelated files."

        subcommand, arguments = git_subcommand(tokens)
        if subcommand == "add" and any(a in ("-A", "--all", ".", ":/", ":/.") or re.match(r"^-[a-zA-Z]*A[a-zA-Z]*$", a) for a in arguments):
            return "ask", "`git add -A`/`.` stages everything at the worktree root (build output, graft/, scratch files). Stage the files you changed by name."
        if subcommand == "push" and any(a in ("-f", "--force") or a.startswith("--force") or (a.startswith("+") and len(a) > 1) for a in arguments):
            return "ask", "Force push rewrites a shared branch. To bring a PR up to date use `gh pr update-branch <number>`."

    return None, None


def main():
    data = json.load(sys.stdin)
    command = (data.get("tool_input") or {}).get("command") or ""
    decision, reason = verdict(command)
    if decision is None:
        return 0
    print(json.dumps({
        "hookSpecificOutput": {
            "hookEventName": "PreToolUse",
            "permissionDecision": decision,
            "permissionDecisionReason": reason,
        }
    }))
    return 0


if __name__ == "__main__":
    sys.exit(main())
