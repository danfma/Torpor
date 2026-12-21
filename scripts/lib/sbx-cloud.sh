#!/usr/bin/env bash
# Shared cloud sandbox runner sourced by scripts/test-cloud.sh and scripts/run-benchmarks-cloud.sh.
# Never executed directly.
#
# Contract:
#   Pre-source caller variables (read once when this library is sourced):
#     SBX_SCRIPT_NAME  - short caller name used as the stderr/log prefix (e.g. "test-cloud").
#     SBX_ROOT         - absolute path to the git worktree whose commits are archived and tested.
#     SBX_TTL          - positive sandbox duration string (e.g. "1h"), validated by sbx_ttl_seconds.
#     SBX_NAME         - caller-assigned sandbox name: unique per invocation for throwaway runs,
#                        or a validated persistent name (length 2..63, [A-Za-z0-9-] with no
#                        leading/trailing dash, not 'default') when SBX_REUSE=1.
#
#   Post-source caller variables (unconditionally reset on `source`; set after sourcing):
#     SBX_TTL_TOTAL    - positive integer seconds computed via sbx_ttl_seconds "$SBX_TTL".
#     SBX_REUSE        - optional (reset to 0): set to 1 to reuse/suspend SBX_NAME instead of
#                        removing it.
#     SBX_REUSE_MIN_TTL_SECONDS
#                      - optional (default 900): positive minimum remaining TTL before
#                        extending/recreating a reusable sandbox (capped at SBX_TTL_TOTAL / 2).
#     SBX_OWNER_FILE   - optional (default ".torpor-reuse-owner"): single-segment basename under
#                        $HOME written on newly created reusable sandboxes and verified on reuse.
#     SBX_OWNER_VALUE  - required non-empty, single-line marker content when SBX_REUSE=1 (no
#                        library default).
#     SBX_REUSE_CLEAN_PATHS
#                      - optional array of caller-specific single-segment basenames under $HOME
#                        (must not include SBX_OWNER_FILE) removed before uploading fresh sources
#                        into a reused sandbox. The library always cleans its own artifacts
#                        (results, results.tar.gz, run.sh, run.pid, run.pgid).
#
#   Internal state (unconditionally reset when this library is sourced; never inherited):
#     SBX_LOCK_DIR, SBX_LOCK_PID_PUBLISHED, SBX_SANDBOX, SBX_CREATING, SBX_OWNS_CREATE, SBX_REUSED,
#     SBX_CLAIMED, SBX_READY, SBX_WOKE, SBX_PREFLIGHT_DONE, SBX_STAGING, SBX_DEADLINE.
#
#   Required call order:
#     1. sbx_ttl_seconds / sbx_size_shape   (validate TTL and shape arguments)
#     2. sbx_install_traps                  (allocate temp staging and register cleanup traps)
#     3. sbx_preflight                      (verify sbx CLI + python3 + login before creating)
#     4. sbx_acquire_lock                   (required for SBX_REUSE=1; released by sbx_cleanup)
#     5. sbx_acquire <aot>                  (or sbx_create <aot> for throwaway callers)
#     6. sbx_upload_tree <commit> <tree>    (archive and upload one or more trees)
#     7. sbx_setup_sandbox <sdk> <rt> <aot> [extra_setup]
#                                           (untar uploaded trees, install missing apt/dotnet/AOT tools)
#     8. sbx_mark_ready                     (for SBX_REUSE=1: switch cleanup from rm to stop)
#     9. sbx_start_detached <run.sh>        (run script MUST end by calling sbx_emit_exit_line)
#    10. sbx_poll_until_done <poll_s> <exit_file> <progress_cmd>
#    11. sbx_collect_results <dest> [prepare_cmd]
#
#   Outputs written by library functions:
#     sbx_size_shape:       SBX_SHAPE, SBX_CPUS, SBX_MEMORY_MIB
#     sbx_install_traps:    SBX_STAGING
#     sbx_preflight:        SBX_PREFLIGHT_DONE
#     sbx_acquire_lock:     SBX_LOCK_DIR, SBX_LOCK_PID_PUBLISHED
#     sbx_create:           SBX_DEADLINE, SBX_CREATING, SBX_SANDBOX, SBX_OWNS_CREATE, SBX_WOKE
#     sbx_acquire:          SBX_DEADLINE, SBX_CREATING, SBX_SANDBOX, SBX_OWNS_CREATE,
#                           SBX_REUSED, SBX_CLAIMED, SBX_READY, SBX_WOKE
#     sbx_lookup_sandbox:   SBX_FOUND, SBX_EXISTING_ID, SBX_EXISTING_STATUS, SBX_EXISTING_CPUS,
#                           SBX_EXISTING_MEMORY_MIB, SBX_EXISTING_HAS_EXPIRY,
#                           SBX_EXISTING_TTL_PAUSED, SBX_EXISTING_REMAINING, SBX_EXISTING_IMAGE
#     sbx_lookup_sandbox_by_id:
#                           SBX_FOUND, SBX_EXISTING_STATUS (resets other SBX_EXISTING_* globals)
#     sbx_upload_tree:      SBX_UPLOADED_TREES
#     sbx_poll_until_done:  SBX_RUN_STATUS, SBX_RUN_ENDED, SBX_TIMED_OUT
#     sbx_read_exit_file:   SBX_RUN_STATUS
#
# Pinned dependencies (pinned for reproducibility; see CONTRIBUTING.md, "Pinned sandbox and test
# dependencies", for how to inspect and renew these values):
#   - SBX_CLOUD_IMAGE: OCI digest of sbx's "shell" kit image.
#   - SBX_DOTNET_INSTALL_SHA256: SHA-256 checksum of Microsoft's dotnet-install.sh, verified inside
#     the sandbox before execution (fails closed on mismatch).

# shellcheck disable=SC2034 # shared constants and state read/written across callers sourcing this lib
SBX_CLOUD_IMAGE="docker.io/sbx/shell@sha256:7eec7a4de30a52cb51661b30d29392fa793bd56c048d0db28144219972d1f4bb"
SBX_DOTNET_INSTALL_URL="https://builds.dotnet.microsoft.com/dotnet/scripts/v1/dotnet-install.sh"
SBX_DOTNET_INSTALL_SHA256="082f7685e156738a1b2e2ed8381a621870d4ce8e8c59278034556f05c186eb2e"
SBX_EXIT_MARKER="TORPOR_EXIT"

SBX_SCRIPT_NAME="${SBX_SCRIPT_NAME:-sbx-cloud}"
SBX_ROOT="${SBX_ROOT:-}"
SBX_TTL="${SBX_TTL:-}"
SBX_TTL_TOTAL=0
SBX_NAME="${SBX_NAME:-}"
SBX_REUSE=0
SBX_REUSE_MIN_TTL_SECONDS=900
SBX_OWNER_FILE=".torpor-reuse-owner"
SBX_OWNER_VALUE=""
SBX_REUSE_CLEAN_PATHS=()
SBX_INTERNAL_CLEAN_PATHS=(results results.tar.gz run.sh run.pid run.pgid)
SBX_LOCK_DIR=""
SBX_LOCK_PID_PUBLISHED=0
SBX_SANDBOX=""
SBX_CREATING=0
SBX_OWNS_CREATE=0
SBX_REUSED=0
SBX_CLAIMED=0
SBX_READY=0
SBX_WOKE=0
SBX_PREFLIGHT_DONE=0
SBX_STAGING=""
SBX_DEADLINE=0
SBX_SHAPE=()
SBX_CPUS=0
SBX_MEMORY_MIB=0
SBX_UPLOADED_TREES=()
SBX_RUN_STATUS=""
SBX_RUN_ENDED=0
SBX_TIMED_OUT=0
SBX_FOUND=0
SBX_EXISTING_ID=""
SBX_EXISTING_STATUS=""
SBX_EXISTING_CPUS=""
SBX_EXISTING_MEMORY_MIB=""
SBX_EXISTING_HAS_EXPIRY=0
SBX_EXISTING_TTL_PAUSED=0
SBX_EXISTING_REMAINING=""
SBX_EXISTING_IMAGE=""

sbx_fail() {
  echo "$SBX_SCRIPT_NAME: $1" >&2
  exit "${2:-1}"
}

sbx_usage() {
  sed -n '2,/^set -euo/p' "$0" | grep '^#' | sed 's/^# \{0,1\}//' >&2
  exit "${1:-2}"
}

sbx_lowercase() {
  printf '%s' "$1" | tr '[:upper:]' '[:lower:]' # bash 3.2 (macOS) has no ${1,,}
}

sbx_sh_quote() {
  local sq="'" rep="'\\''"
  printf '%s%s%s' "$sq" "${1//$sq/$rep}" "$sq"
}

sbx_pid_state() {
  local pid="$1"
  python3 -c '
import os, sys
pid = int(sys.argv[1])
try:
    os.kill(pid, 0)
except ProcessLookupError:
    print("dead")
except PermissionError:
    print("alive")
else:
    print("alive")
' "$pid"
}

sbx_ttl_seconds() {
  local value seconds
  value="$(sbx_lowercase "$1")"

  if [ -z "$value" ] || [[ ! "$value" =~ ^(([0-9]+)h)?(([0-9]+)m)?(([0-9]+)s)?$ ]]; then
    sbx_fail "--ttl takes a duration such as 1h, 45m or 1h30m." 2
  fi

  # 10#: a leading zero (08m) is decimal, not octal.
  seconds=$((10#${BASH_REMATCH[2]:-0} * 3600 + 10#${BASH_REMATCH[4]:-0} * 60 + 10#${BASH_REMATCH[6]:-0}))

  if [ "$seconds" -le 0 ]; then
    sbx_fail "--ttl must be longer than zero." 2
  fi

  echo "$seconds"
}

sbx_size_shape() {
  case "$1" in
    micro)
      SBX_SHAPE=(--cpus 1 --memory 2g)
      SBX_CPUS=1
      SBX_MEMORY_MIB=2048
      ;;
    small)
      SBX_SHAPE=(--cpus 2 --memory 4g)
      SBX_CPUS=2
      SBX_MEMORY_MIB=4096
      ;;
    medium)
      SBX_SHAPE=(--cpus 4 --memory 8g)
      SBX_CPUS=4
      SBX_MEMORY_MIB=8192
      ;;
    large)
      SBX_SHAPE=(--cpus 8 --memory 16g)
      SBX_CPUS=8
      SBX_MEMORY_MIB=16384
      ;;
    xl)
      SBX_SHAPE=(--cpus 16 --memory 32g)
      SBX_CPUS=16
      SBX_MEMORY_MIB=32768
      ;;
    *) sbx_usage 2 ;;
  esac
}

sbx_shape_label() {
  local cpus="$1" mem_mib="$2"

  case "${cpus}:${mem_mib}" in
    1:2048) echo "micro (1 vCPU / 2 GiB)" ;;
    2:4096) echo "small (2 vCPU / 4 GiB)" ;;
    4:8192) echo "medium (4 vCPU / 8 GiB)" ;;
    8:16384) echo "large (8 vCPU / 16 GiB)" ;;
    16:32768) echo "xl (16 vCPU / 32 GiB)" ;;
    *) echo "${cpus} vCPU / ${mem_mib} MiB" ;;
  esac
}

sbx_validate_sandbox_name() {
  local name="$1" lower=""

  lower="$(LC_ALL=C sbx_lowercase "$name")"
  if [ "$lower" = "default" ]; then
    sbx_fail "--reuse sandbox name cannot be 'default'." 2
  fi

  if [ "${#name}" -lt 2 ] || [ "${#name}" -gt 63 ] \
    || ! LC_ALL=C bash -c '[[ "$1" =~ ^[A-Za-z0-9][A-Za-z0-9-]{0,61}[A-Za-z0-9]$ ]]' _ "$name"; then
    sbx_fail "--reuse takes a sandbox name (length 2..63, ASCII letters/digits/hyphens, no leading/trailing hyphen, not 'default')." 2
  fi
}

sbx_acquire_lock() {
  local lock_base="${XDG_RUNTIME_DIR:-${TMPDIR:-/tmp}}" lock_dir="" tmp_pid=""
  local owner_pid="" state=""

  [ -n "$SBX_NAME" ] || sbx_fail "SBX_NAME must be set before sbx_acquire_lock." 2
  sbx_validate_sandbox_name "$SBX_NAME"

  lock_base="${lock_base%/}"
  [ -d "$lock_base" ] || sbx_fail "lock directory root '$lock_base' does not exist." 1
  lock_base="$(cd "$lock_base" && pwd -P)" || sbx_fail "could not resolve lock directory root." 1
  lock_dir="${lock_base}/torpor-sbx-${SBX_NAME}.lock"

  if mkdir -m 0700 "$lock_dir" 2> /dev/null; then
    SBX_LOCK_PID_PUBLISHED=0
    SBX_LOCK_DIR="$lock_dir"
  elif [ ! -e "$lock_dir" ] && [ ! -L "$lock_dir" ] && mkdir -m 0700 "$lock_dir" 2> /dev/null; then
    SBX_LOCK_PID_PUBLISHED=0
    SBX_LOCK_DIR="$lock_dir"
  fi

  if [ "$SBX_LOCK_DIR" = "$lock_dir" ]; then
    tmp_pid="$lock_dir/.pid.$$"
    printf '%s\n' "$$" > "$tmp_pid"
    mv -f "$tmp_pid" "$lock_dir/pid"
    SBX_LOCK_PID_PUBLISHED=1
    return 0
  fi

  if [ ! -e "$lock_dir" ] && [ ! -L "$lock_dir" ]; then
    sbx_fail "could not create lock directory '$lock_dir'." 1
  fi

  if [ -L "$lock_dir" ]; then
    sbx_fail "refusing symlink lock path '$lock_dir'." 2
  fi

  if [ -f "$lock_dir/pid" ] && [ ! -L "$lock_dir/pid" ]; then
    owner_pid="$(cat "$lock_dir/pid" 2> /dev/null || true)"
    if [[ "$owner_pid" =~ ^[0-9]+$ ]] && [ "$owner_pid" -gt 1 ]; then
      state="$(sbx_pid_state "$owner_pid" 2> /dev/null || echo "alive")"
      if [ "$state" = "dead" ]; then
        sbx_fail "reusable sandbox '$SBX_NAME' has a stale lock from dead PID $owner_pid ($lock_dir); verify no local run is active and remove '$lock_dir'." 2
      fi
      sbx_fail "reusable sandbox '$SBX_NAME' is already locked by active PID $owner_pid ($lock_dir); wait for the other run." 2
    fi
  fi

  sbx_fail "reusable sandbox '$SBX_NAME' is locked ($lock_dir); verify no local run is active and remove '$lock_dir'." 2
}

# A value read from a commit that is interpolated into the sandbox's shell: digits, letters, dots
# and dashes only.
sbx_checked_version() {
  if [[ ! "$3" =~ ^[0-9][0-9A-Za-z.-]*$ ]]; then
    sbx_fail "could not read $1 from $2 (got '$3')."
  fi

  echo "$3"
}

# From the commit the sandbox receives, not from the working tree. Extracted without `| head` to
# avoid SIGPIPE under `set -o pipefail` when `head` closes the pipe early.
sbx_sdk_version_of() {
  local content matches
  content="$(git -C "$SBX_ROOT" show "$1:global.json")" \
    || sbx_fail "could not read global.json from $1."
  matches="$(sed -n 's/.*"version": *"\([^"]*\)".*/\1/p' <<< "$content")"
  sbx_checked_version "the SDK version of global.json" "$1" "${matches%%$'\n'*}"
}

# Interruptible: a signal ends the wait at once instead of after the sleep.
sbx_pause() {
  sleep "$1" &
  wait $!
}

# Retries a step whose loss would throw away a finished run (results, exit status) or leak the
# sandbox.
sbx_patiently() {
  local attempt

  for attempt in 1 2 3; do
    if "$@"; then
      return 0
    fi

    [ "$attempt" -eq 3 ] || sbx_pause 10
  done

  return 1
}

# shellcheck disable=SC2329 # called through sbx_patiently
sbx_remove_sandbox() {
  sbx --cloud rm --force "$1" > /dev/null 2>&1 < /dev/null
}

# shellcheck disable=SC2329 # called through sbx_patiently
sbx_stop_sandbox() {
  sbx --cloud stop "$1" > /dev/null 2>&1 < /dev/null
}

# Parses `sbx --cloud ls --format json` safely with python3 for exact name match.
sbx_lookup_sandbox() {
  local target_name="$1" listing="" parsed=""

  SBX_FOUND=0
  SBX_EXISTING_ID=""
  SBX_EXISTING_STATUS=""
  SBX_EXISTING_CPUS=""
  SBX_EXISTING_MEMORY_MIB=""
  SBX_EXISTING_HAS_EXPIRY=0
  SBX_EXISTING_TTL_PAUSED=0
  SBX_EXISTING_REMAINING=""
  SBX_EXISTING_IMAGE=""

  listing="$(sbx --cloud ls --format json < /dev/null)" || return 1

  parsed="$(
    python3 -c '
import datetime, json, re, sys

name = sys.argv[1]
try:
    data = json.load(sys.stdin)
except Exception as exc:
    sys.stderr.write(f"invalid JSON from sbx ls: {exc}\n")
    sys.exit(1)

if not isinstance(data, list):
    sys.stderr.write("expected JSON array from sbx ls\n")
    sys.exit(1)

matches = [item for item in data if isinstance(item, dict) and item.get("name") == name]
if len(matches) > 1:
    sys.stderr.write(f"multiple sandboxes share the name {name!r}\n")
    sys.exit(2)

if not matches:
    print("0")
    sys.exit(0)

entry = matches[0]
sid = entry.get("id")
status = entry.get("status")
cpus = entry.get("cpus")
mem = entry.get("memory_mib")
expires_raw = entry.get("expires_at")
ttl_paused = 1 if entry.get("ttl_paused") is True else 0
image = entry.get("image") or ""

if not isinstance(sid, str) or not re.fullmatch(r"sbx_[a-z0-9]+", sid):
    sys.stderr.write(f"unexpected sandbox id for {name!r}: {sid!r}\n")
    sys.exit(1)
if not isinstance(status, str) or not status or any(ch in status for ch in "\r\n"):
    sys.stderr.write(f"unexpected sandbox status for {name!r}: {status!r}\n")
    sys.exit(1)
if isinstance(cpus, bool) or not isinstance(cpus, int):
    sys.stderr.write(f"unexpected cpus for {name!r}: {cpus!r}\n")
    sys.exit(1)
if isinstance(mem, bool) or not isinstance(mem, int):
    sys.stderr.write(f"unexpected memory_mib for {name!r}: {mem!r}\n")
    sys.exit(1)
if not isinstance(image, str) or any(ch in image for ch in "\r\n"):
    image = ""

def parse_rfc3339(raw):
    text = raw.strip()
    if text.endswith(("Z", "z")):
        text = text[:-1] + "+00:00"
    match = re.fullmatch(
        r"(\d{4}-\d{2}-\d{2})[Tt ](\d{2}:\d{2}:\d{2})(?:\.(\d+))?([+-]\d{2}:\d{2})?",
        text,
    )
    if not match:
        raise ValueError(f"unrecognized timestamp format: {raw!r}")
    date_part, time_part, frac, tz = match.groups()
    tz = tz or "+00:00"
    if frac is not None:
        frac6 = (frac + "000000")[:6]
        text = f"{date_part}T{time_part}.{frac6}{tz}"
    else:
        text = f"{date_part}T{time_part}{tz}"
    dt = datetime.datetime.fromisoformat(text)
    if dt.tzinfo is None:
        dt = dt.replace(tzinfo=datetime.timezone.utc)
    return dt

has_expiry = 0
remaining = 0
if isinstance(expires_raw, str) and expires_raw:
    try:
        dt = parse_rfc3339(expires_raw)
        now = datetime.datetime.now(datetime.timezone.utc)
        remaining = int((dt - now).total_seconds())
        has_expiry = 1
    except Exception as exc:
        sys.stderr.write(f"warning: could not parse expires_at {expires_raw!r} for {name!r}: {exc}\n")
        has_expiry = 0
        remaining = 0

print("1")
print(sid)
print(status)
print(cpus)
print(mem)
print(has_expiry)
print(ttl_paused)
print(remaining)
print(image)
' "$target_name" <<< "$listing"
  )" || return 1

  {
    IFS= read -r SBX_FOUND
    if [ "$SBX_FOUND" = 1 ]; then
      IFS= read -r SBX_EXISTING_ID
      IFS= read -r SBX_EXISTING_STATUS
      IFS= read -r SBX_EXISTING_CPUS
      IFS= read -r SBX_EXISTING_MEMORY_MIB
      IFS= read -r SBX_EXISTING_HAS_EXPIRY
      IFS= read -r SBX_EXISTING_TTL_PAUSED
      IFS= read -r SBX_EXISTING_REMAINING
      IFS= read -r SBX_EXISTING_IMAGE || true
    fi
  } <<< "$parsed"
}

# Looks up a sandbox by exact ID in `sbx --cloud ls --format json`.
# Sets SBX_FOUND (0 or 1) and, when found, SBX_EXISTING_STATUS.
sbx_lookup_sandbox_by_id() {
  local target_id="${1:-}" listing="" parsed=""

  SBX_FOUND=0
  SBX_EXISTING_ID=""
  SBX_EXISTING_STATUS=""
  SBX_EXISTING_CPUS=""
  SBX_EXISTING_MEMORY_MIB=""
  SBX_EXISTING_HAS_EXPIRY=0
  SBX_EXISTING_TTL_PAUSED=0
  SBX_EXISTING_REMAINING=""
  SBX_EXISTING_IMAGE=""

  [ -n "$target_id" ] || return 1
  listing="$(sbx --cloud ls --format json 2> /dev/null < /dev/null)" || return 1

  parsed="$(
    python3 -c '
import json, sys

sid = sys.argv[1]
try:
    data = json.load(sys.stdin)
except Exception:
    sys.exit(1)

if not isinstance(data, list):
    sys.exit(1)

matches = [item for item in data if isinstance(item, dict) and item.get("id") == sid]
if len(matches) > 1:
    sys.exit(1)
if not matches:
    print("0")
    sys.exit(0)

status = matches[0].get("status")
if not isinstance(status, str) or not status or any(ch in status for ch in "\r\n"):
    sys.exit(1)
print("1")
print(status)
' "$target_id" <<< "$listing"
  )" || return 1

  {
    IFS= read -r SBX_FOUND
    if [ "$SBX_FOUND" = 1 ]; then
      IFS= read -r SBX_EXISTING_STATUS || true
    fi
  } <<< "$parsed"
}

# shellcheck disable=SC2329 # called through sbx_patiently
sbx_sandbox_stopping_or_stopped() {
  [ -n "$SBX_SANDBOX" ] || return 1
  sbx_lookup_sandbox_by_id "$SBX_SANDBOX" || return 1

  if [ "$SBX_FOUND" = 0 ]; then
    echo "$SBX_SCRIPT_NAME: warning: reusable sandbox $SBX_NAME ($SBX_SANDBOX) is already absent; nothing to stop." >&2
    return 0
  fi

  case "$SBX_EXISTING_STATUS" in
    stopping | stopped) return 0 ;;
    *) return 1 ;;
  esac
}

# Best-effort stop of any lingering ~/run.pid process tree (reading PGID from /proc without procps)
# and removal of leftover containers with anonymous volumes (preserving pulled Docker images such
# as postgres:18-alpine).
sbx_remote_cleanup_run() {
  # shellcheck disable=SC2016 # expands inside the sandbox
  sbx_remote '
    read_pgrp() {
      local target_pid="$1" content="" rest="" _st="" _pp="" pg=""
      [ -r "/proc/$target_pid/stat" ] || return 1
      content="$(cat "/proc/$target_pid/stat" 2> /dev/null || true)"
      [ -n "$content" ] || return 1
      rest="${content##*) }"
      read -r _st _pp pg _ <<< "$rest"
      case "$pg" in
        "" | *[!0-9]*) return 1 ;;
        *) [ "$pg" -gt 0 ] || return 1 ;;
      esac
      printf "%s\n" "$pg"
    }

    kill_group() {
      local sig="$1" target_pgid="$2" self_pgid=""
      case "$target_pgid" in
        "" | *[!0-9]*) return 0 ;;
      esac
      [ "$target_pgid" -gt 1 ] || return 0
      self_pgid="$(read_pgrp "$$" 2> /dev/null || true)"
      case "$self_pgid" in
        "" | *[!0-9]*) return 0 ;;
      esac
      [ "$self_pgid" -gt 0 ] || return 0
      [ "$target_pgid" != "$self_pgid" ] || return 0
      kill -"$sig" -- "-$target_pgid" 2> /dev/null || true
    }

    pid=""
    if [ -f ~/run.pid ]; then
      pid="$(cat ~/run.pid 2> /dev/null || true)"
      case "$pid" in
        "" | *[!0-9]*) pid="" ;;
        *) [ "$pid" -gt 1 ] || pid="" ;;
      esac
    fi

    recorded_pgid=""
    if [ -f ~/run.pgid ]; then
      cand="$(cat ~/run.pgid 2> /dev/null || true)"
      case "$cand" in
        "" | *[!0-9]*) ;;
        *) [ "$cand" -gt 1 ] && recorded_pgid="$cand" ;;
      esac
    fi

    live_pgrp=""
    if [ -n "$pid" ]; then
      live_pgrp="$(read_pgrp "$pid" 2> /dev/null || true)"
    fi

    target_pgid=""
    if [ -n "$live_pgrp" ]; then
      if [ "$live_pgrp" = "$pid" ] || { [ -n "$recorded_pgid" ] && [ "$live_pgrp" = "$recorded_pgid" ]; }; then
        target_pgid="$live_pgrp"
      fi
    elif [ -n "$recorded_pgid" ]; then
      target_pgid="$recorded_pgid"
    fi

    signaled=0
    if [ -n "$target_pgid" ]; then
      if kill -0 -- "-$target_pgid" 2> /dev/null; then
        kill_group TERM "$target_pgid"
        signaled=1
      fi
    elif [ -z "$recorded_pgid" ] && [ -n "$pid" ] && kill -0 "$pid" 2> /dev/null; then
      kill -TERM "$pid" 2> /dev/null || true
      signaled=1
    fi

    if [ "$signaled" = 1 ]; then
      if [ -n "$target_pgid" ] && kill -0 -- "-$target_pgid" 2> /dev/null; then
        sleep 1
        if kill -0 -- "-$target_pgid" 2> /dev/null; then
          kill_group KILL "$target_pgid"
        fi
      elif [ -z "$recorded_pgid" ] && [ -z "$target_pgid" ] && [ -n "$pid" ] && kill -0 "$pid" 2> /dev/null; then
        sleep 1
        if kill -0 "$pid" 2> /dev/null; then
          kill -KILL "$pid" 2> /dev/null || true
        fi
      fi
    fi

    rm -f ~/run.pid ~/run.pgid

    if docker info > /dev/null 2>&1; then
      docker ps -aq | xargs -r docker rm -fv > /dev/null 2>&1 || true
    fi
  '
}

# Removal is confirmed only by a listing that succeeds and parses as a JSON array with no exact
# match for the name or ID: sbx 0.55 reports success when removing an unknown ID.
# shellcheck disable=SC2329 # called through sbx_patiently
sbx_sandbox_absent() {
  local listing=""

  listing="$(sbx --cloud ls --format json 2> /dev/null < /dev/null)" || return 1

  python3 -c '
import json, sys

name = sys.argv[1]
sid = sys.argv[2]
try:
    data = json.load(sys.stdin)
except Exception:
    sys.exit(1)

if not isinstance(data, list):
    sys.exit(1)

for item in data:
    if not isinstance(item, dict):
        continue
    if name and item.get("name") == name:
        sys.exit(1)
    if sid and item.get("id") == sid:
        sys.exit(1)

sys.exit(0)
' "$SBX_NAME" "$SBX_SANDBOX" <<< "$listing"
}

# shellcheck disable=SC2329 # installed via sbx_install_traps
sbx_cleanup() {
  local status=$? target="$SBX_SANDBOX" lookup_ok=0 cur_pid=""

  # A second Ctrl+C must not interrupt the cleanup.
  trap '' INT TERM HUP

  # A reusable sandbox falls into four disjoint states:
  #   1. Ready (or claimed/woken without OWNS_CREATE): suspend (stop), and only run remote process
  #      cleanup when SBX_CLAIMED=1 and the sandbox is currently running.
  #   2. Not ready with OWNS_CREATE=1: remove by ID only (never blindly by name).
  #   3. Create failed before returning an ID: warn to inspect `sbx --cloud ls`, never rm by name.
  #   4. Unverified pre-existing sandbox (neither claimed, woken, ready, nor owned): touch nothing.
  if [ "$SBX_REUSE" = 1 ]; then
    if [ "$SBX_OWNS_CREATE" = 1 ] && [ "$SBX_READY" = 0 ] && [ -n "$target" ]; then
      sbx_patiently sbx_remove_sandbox "$target" || true

      if ! sbx_patiently sbx_sandbox_absent; then
        echo "$SBX_SCRIPT_NAME: could not confirm the removal of the sandbox $SBX_NAME ($target); its --ttl of $SBX_TTL deletes it at the latest. Remove it now: sbx --cloud rm --force $target" >&2
        status=4
      fi
    elif [ -n "$target" ] && { [ "$SBX_READY" = 1 ] || [ "$SBX_CLAIMED" = 1 ] || [ "$SBX_WOKE" = 1 ]; }; then
      if sbx_lookup_sandbox_by_id "$target" 2> /dev/null; then
        lookup_ok=1
      fi

      if [ "$lookup_ok" = 1 ] && [ "$SBX_FOUND" = 0 ]; then
        echo "$SBX_SCRIPT_NAME: warning: reusable sandbox $SBX_NAME ($target) is already absent; nothing to stop." >&2
      else
        if [ "$SBX_CLAIMED" = 1 ] && [ "$lookup_ok" = 1 ] && [ "$SBX_EXISTING_STATUS" = "running" ]; then
          sbx_remote_cleanup_run > /dev/null 2>&1 || true
        fi

        if [ "$lookup_ok" = 0 ] \
          || { [ "$SBX_EXISTING_STATUS" != "stopping" ] && [ "$SBX_EXISTING_STATUS" != "stopped" ]; }; then
          sbx_patiently sbx_stop_sandbox "$target" || true

          if ! sbx_patiently sbx_sandbox_stopping_or_stopped; then
            echo "$SBX_SCRIPT_NAME: could not confirm that sandbox $SBX_NAME ($target) is stopping or stopped; stop it now: sbx --cloud stop $target (or remove: sbx --cloud rm --force $target)" >&2
            status=4
          fi
        fi
      fi
    elif [ "$SBX_CREATING" = 1 ]; then
      echo "$SBX_SCRIPT_NAME: warning: creation of reusable sandbox '$SBX_NAME' failed before an ID was returned; run 'sbx --cloud ls' to check for any partial sandbox." >&2
    fi
  else
    # By name when create was interrupted before it reported the ID.
    if [ -z "$target" ] && [ "$SBX_CREATING" = 1 ]; then
      target="$SBX_NAME"
    fi

    if [ -n "$target" ]; then
      # A sandbox left behind bills until its TTL: exit 4 over any other status, so it is never missed.
      # Removal by name fails when create never registered it; the listing then decides.
      sbx_patiently sbx_remove_sandbox "$target" || true

      if [ "$target" != "$SBX_NAME" ] && ! sbx_sandbox_absent; then
        sbx_patiently sbx_remove_sandbox "$SBX_NAME" || true
      fi

      if ! sbx_patiently sbx_sandbox_absent; then
        echo "$SBX_SCRIPT_NAME: could not confirm the removal of the sandbox $SBX_NAME (${SBX_SANDBOX:-no ID reported}); its --ttl of $SBX_TTL deletes it at the latest. Remove it now: sbx --cloud rm --force ${SBX_SANDBOX:-$SBX_NAME}" >&2
        status=4
      fi
    fi
  fi

  if [ -n "$SBX_LOCK_DIR" ] && [ ! -L "$SBX_LOCK_DIR" ]; then
    rm -f "$SBX_LOCK_DIR/.pid.$$"
    cur_pid="$(cat "$SBX_LOCK_DIR/pid" 2> /dev/null || true)"
    if [ "$SBX_LOCK_PID_PUBLISHED" = 0 ] && [ ! -e "$SBX_LOCK_DIR/pid" ]; then
      rmdir "$SBX_LOCK_DIR" 2> /dev/null || true
    elif [ "$cur_pid" = "$$" ]; then
      rm -f "$SBX_LOCK_DIR/pid"
      rmdir "$SBX_LOCK_DIR" 2> /dev/null || true
    fi
    SBX_LOCK_DIR=""
    SBX_LOCK_PID_PUBLISHED=0
  fi

  [ -z "$SBX_STAGING" ] || rm -rf "$SBX_STAGING"

  exit "$status"
}

sbx_install_traps() {
  SBX_STAGING="$(mktemp -d)"
  trap sbx_cleanup EXIT
  trap 'exit 130' INT
  trap 'exit 143' TERM
  trap 'exit 129' HUP
}

sbx_remote() {
  sbx --cloud exec "$SBX_SANDBOX" bash -c "$1" < /dev/null
}

sbx_preflight() {
  command -v sbx > /dev/null 2>&1 || sbx_fail "sbx is not installed or not on PATH."
  command -v python3 > /dev/null 2>&1 || sbx_fail "python3 is required for sbx JSON parsing."
  sbx --cloud ls --format json > /dev/null 2>&1 < /dev/null \
    || sbx_fail "could not list cloud sandboxes (check 'sbx login')."
  SBX_PREFLIGHT_DONE=1
}

sbx_compute_deadline() {
  local effective_ttl="$1" margin

  margin=$((effective_ttl / 5))
  if [ "$margin" -gt 120 ]; then
    margin=120
  fi
  SBX_DEADLINE=$(($(date +%s) + effective_ttl - margin))
}

sbx_create() {
  local aot="$1" host created sandbox_matches
  local allowed=(
    deb.debian.org security.debian.org
    builds.dotnet.microsoft.com
    api.nuget.org '*.nuget.org'
    # Image blobs come from the CDN host; a wildcard matches one label only, so it is named in full.
    registry-1.docker.io auth.docker.io '*.docker.io' production.cloudfront.docker.com
  )
  local network=()

  [ -n "$SBX_NAME" ] || sbx_fail "SBX_NAME must be set before sbx_create."
  if [[ ! "$SBX_TTL_TOTAL" =~ ^[0-9]+$ ]] || [ "$SBX_TTL_TOTAL" -le 0 ]; then
    sbx_fail "SBX_TTL_TOTAL must be greater than zero before sbx_create."
  fi
  [ "${#SBX_SHAPE[@]}" -gt 0 ] || sbx_fail "SBX_SHAPE must be set via sbx_size_shape before sbx_create."

  [ "$SBX_PREFLIGHT_DONE" = 1 ] || sbx_preflight

  # The image's base libraries (libc6, zlib1g, gcc-14-base, libcrypt1...) are Docker Hardened Images
  # rebuilds (versions ending in +dhiN), and Debian's -dev packages depend on the exact Debian builds,
  # so clang cannot come from deb.debian.org. dhi.io, the image's own apt source (signed with a keyring
  # the image ships), has the matching -dev builds. Reusable sandboxes allow dhi.io upfront so one
  # sandbox serves both --no-aot and AOT runs; throwaway JIT runs keep their tighter allowlist.
  if [ "$aot" = 1 ] || [ "$SBX_REUSE" = 1 ]; then
    allowed+=(dhi.io)
  fi

  for host in "${allowed[@]}"; do
    network+=(--allow-network "$host")
  done

  # Compute the polling deadline before `create` with a margin below TTL so there is time to pull
  # partial logs and results before sbx deletes the sandbox at --ttl.
  sbx_compute_deadline "$SBX_TTL_TOTAL"

  SBX_CREATING=1
  SBX_OWNS_CREATE=0
  created="$(
    sbx --cloud create --name "$SBX_NAME" --image-ref "$SBX_CLOUD_IMAGE" "${SBX_SHAPE[@]}" \
      --platform linux/amd64 --ttl "$SBX_TTL" --on-timeout delete --no-progress --no-input \
      "${network[@]}" < /dev/null
  )" || sbx_fail "sbx could not create the sandbox."

  sandbox_matches="$(grep -oE 'sbx_[a-z0-9]+' <<< "$created" || true)"
  SBX_SANDBOX="${sandbox_matches%%$'\n'*}"
  [ -n "$SBX_SANDBOX" ] || sbx_fail "sbx did not report a sandbox ID."
  SBX_OWNS_CREATE=1
  SBX_WOKE=1
}

sbx_mark_ready() {
  SBX_CLAIMED=1
  SBX_READY=1
  SBX_OWNS_CREATE=0
}

sbx_clear_reuse_state() {
  SBX_SANDBOX=""
  SBX_REUSED=0
  SBX_CLAIMED=0
  SBX_READY=0
  SBX_WOKE=0
  SBX_OWNS_CREATE=0
}

sbx_validate_reuse_config() {
  local entry=""

  [ -n "$SBX_LOCK_DIR" ] || sbx_fail "sbx_acquire_lock must be called before sbx_acquire when SBX_REUSE=1." 2
  if [ "$(basename -- "$SBX_LOCK_DIR")" != "torpor-sbx-${SBX_NAME}.lock" ]; then
    sbx_fail "SBX_LOCK_DIR ('$SBX_LOCK_DIR') does not match sandbox '$SBX_NAME'." 2
  fi

  if [ "$SBX_OWNER_FILE" = "." ] || [ "$SBX_OWNER_FILE" = ".." ] \
    || ! LC_ALL=C bash -c '[[ "$1" =~ ^[A-Za-z0-9._-]+$ ]]' _ "$SBX_OWNER_FILE"; then
    sbx_fail "SBX_OWNER_FILE must be a single-segment basename matching ^[A-Za-z0-9._-]+$." 2
  fi

  for entry in "${SBX_INTERNAL_CLEAN_PATHS[@]}"; do
    if [ "$SBX_OWNER_FILE" = "$entry" ]; then
      sbx_fail "SBX_OWNER_FILE must not collide with internal cleanup path '$entry'." 2
    fi
  done

  [ -n "$SBX_OWNER_VALUE" ] || sbx_fail "SBX_OWNER_VALUE must be non-empty when SBX_REUSE=1." 2
  case "$SBX_OWNER_VALUE" in
    *$'\n'* | *$'\r'*) sbx_fail "SBX_OWNER_VALUE must not contain newlines." 2 ;;
  esac

  if ! LC_ALL=C bash -c '[[ "$1" =~ ^[0-9]+$ ]]' _ "$SBX_REUSE_MIN_TTL_SECONDS" \
    || [ "$SBX_REUSE_MIN_TTL_SECONDS" -le 0 ]; then
    sbx_fail "SBX_REUSE_MIN_TTL_SECONDS must be a positive integer (got '$SBX_REUSE_MIN_TTL_SECONDS')." 2
  fi

  for entry in ${SBX_REUSE_CLEAN_PATHS[@]+"${SBX_REUSE_CLEAN_PATHS[@]}"}; do
    if [ "$entry" = "." ] || [ "$entry" = ".." ] \
      || ! LC_ALL=C bash -c '[[ "$1" =~ ^[A-Za-z0-9._-]+$ ]]' _ "$entry"; then
      sbx_fail "invalid SBX_REUSE_CLEAN_PATHS entry '$entry'." 2
    fi
    if [ "$entry" = "$SBX_OWNER_FILE" ]; then
      sbx_fail "SBX_REUSE_CLEAN_PATHS must not include SBX_OWNER_FILE ('$SBX_OWNER_FILE')." 2
    fi
  done
}

sbx_write_owner_marker() {
  local file_q="" val_q=""
  file_q="$(sbx_sh_quote "$SBX_OWNER_FILE")"
  val_q="$(sbx_sh_quote "$SBX_OWNER_VALUE")"
  sbx_remote "printf '%s\n' $val_q > ~/$file_q" \
    || sbx_fail "could not write ownership marker ~/$SBX_OWNER_FILE in $SBX_SANDBOX."
}

sbx_validate_reused_entry() {
  local expected_id="${1:-}" want_label="" got_label=""

  want_label="$(sbx_shape_label "$SBX_CPUS" "$SBX_MEMORY_MIB")"
  got_label="$(sbx_shape_label "$SBX_EXISTING_CPUS" "$SBX_EXISTING_MEMORY_MIB")"

  if [ -n "$expected_id" ] && [ "$SBX_EXISTING_ID" != "$expected_id" ]; then
    sbx_clear_reuse_state
    sbx_fail "reusable sandbox '$SBX_NAME' changed ID from $expected_id to $SBX_EXISTING_ID during acquisition; refusing to modify it." 2
  fi

  if [ "$SBX_EXISTING_CPUS" != "$SBX_CPUS" ] || [ "$SBX_EXISTING_MEMORY_MIB" != "$SBX_MEMORY_MIB" ]; then
    sbx_clear_reuse_state
    sbx_fail "reusable sandbox '$SBX_NAME' ($SBX_EXISTING_ID) is $got_label, not $want_label; remove it first with: sbx --cloud rm --force $SBX_NAME" 2
  fi

  if [ "$SBX_EXISTING_IMAGE" != "$SBX_CLOUD_IMAGE" ]; then
    sbx_clear_reuse_state
    sbx_fail "reusable sandbox '$SBX_NAME' ($SBX_EXISTING_ID) uses image '${SBX_EXISTING_IMAGE:-none}' (expected '$SBX_CLOUD_IMAGE'); remove it first with: sbx --cloud rm --force $SBX_NAME" 2
  fi
}

# Ensures a claimed reusable sandbox has enough remaining TTL (capped at SBX_TTL_TOTAL / 2 so short
# --ttl values never falsely trigger recreation). Returns 0 to continue reusing, or 10 if the
# sandbox vanished or was removed and must be recreated. Must only run AFTER ownership and inactive
# ~/run.pid are verified.
sbx_ensure_ttl() {
  local expected_id="$1" prev_ttl_paused="$2" min_ttl="$SBX_REUSE_MIN_TTL_SECONDS"
  local half_ttl=$((SBX_TTL_TOTAL / 2)) poll=0 ttl_go="" ttl_ok=0 attempt=0 expiring_id=""

  if [ "$min_ttl" -gt "$half_ttl" ]; then
    min_ttl="$half_ttl"
  fi
  if [ "$min_ttl" -lt 1 ]; then
    min_ttl=1
  fi

  sbx_lookup_sandbox "$SBX_NAME" || sbx_fail "could not re-check TTL for '$SBX_NAME'."
  if [ "$SBX_FOUND" = 0 ]; then
    sbx_clear_reuse_state
    return 10
  fi
  sbx_validate_reused_entry "$expected_id"

  # Only poll when we woke a stopped sandbox or its TTL was previously paused.
  if [ "$SBX_WOKE" = 1 ] || [ "$prev_ttl_paused" = 1 ]; then
    while [ "$SBX_EXISTING_TTL_PAUSED" = 1 ] || [ "$SBX_EXISTING_HAS_EXPIRY" = 0 ]; do
      poll=$((poll + 1))
      [ "$poll" -lt 6 ] || break
      sbx_pause 2
      sbx_lookup_sandbox "$SBX_NAME" || sbx_fail "could not re-check TTL for '$SBX_NAME'."
      if [ "$SBX_FOUND" = 0 ]; then
        sbx_clear_reuse_state
        return 10
      fi
      sbx_validate_reused_entry "$expected_id"
    done
  fi

  if [ "$SBX_EXISTING_HAS_EXPIRY" = 0 ]; then
    echo "$SBX_SCRIPT_NAME: warning: expires_at is absent or invalid for active sandbox $SBX_NAME ($SBX_EXISTING_ID); using local --ttl deadline." >&2
    return 0
  fi

  if [ "$SBX_EXISTING_TTL_PAUSED" = 1 ]; then
    return 0
  fi

  if [ "$SBX_EXISTING_REMAINING" -ge "$min_ttl" ]; then
    return 0
  fi

  ttl_go="$(sbx_lowercase "$SBX_TTL")"
  echo "$SBX_SCRIPT_NAME: extending TTL of $SBX_NAME ($SBX_EXISTING_ID) by +$ttl_go (${SBX_EXISTING_REMAINING}s left, min ${min_ttl}s)" >&2
  for attempt in 1 2 3; do
    if sbx --cloud ttl "+$ttl_go" "$SBX_EXISTING_ID" > /dev/null < /dev/null; then
      ttl_ok=1
      break
    fi
    [ "$attempt" -eq 3 ] || sbx_pause 3
  done

  sbx_lookup_sandbox "$SBX_NAME" || sbx_fail "could not re-check TTL for '$SBX_NAME'."
  if [ "$SBX_FOUND" = 0 ]; then
    sbx_clear_reuse_state
    return 10
  fi
  sbx_validate_reused_entry "$expected_id"

  if [ "$SBX_EXISTING_HAS_EXPIRY" = 1 ] && [ "$SBX_EXISTING_REMAINING" -ge "$min_ttl" ]; then
    return 0
  fi

  if [ "$ttl_ok" = 1 ] && [ "$SBX_EXISTING_HAS_EXPIRY" = 0 ]; then
    return 0
  fi

  expiring_id="$SBX_EXISTING_ID"
  echo "$SBX_SCRIPT_NAME: $SBX_NAME ($expiring_id) could not reach ${min_ttl}s TTL (${SBX_EXISTING_REMAINING}s left); recreating it" >&2
  # Set SBX_SANDBOX and SBX_OWNS_CREATE=1 before clearing READY/CLAIMED/WOKE so an interrupt
  # during removal still completes/warns on removal.
  SBX_SANDBOX="$expiring_id"
  SBX_OWNS_CREATE=1
  SBX_REUSED=0
  SBX_CLAIMED=0
  SBX_READY=0
  SBX_WOKE=0
  sbx_patiently sbx_remove_sandbox "$expiring_id" || true
  if ! sbx_patiently sbx_sandbox_absent; then
    echo "$SBX_SCRIPT_NAME: could not confirm removal of expiring sandbox $SBX_NAME ($expiring_id); remove it with: sbx --cloud rm --force $expiring_id" >&2
    SBX_SANDBOX=""
    SBX_OWNS_CREATE=0
    exit 4
  fi
  sbx_clear_reuse_state
  SBX_FOUND=0
  return 10
}

sbx_ensure_docker() {
  # shellcheck disable=SC2016 # expands inside the sandbox
  sbx_remote '
    set -e
    wait_docker() {
      local secs="$1" i=0
      while [ "$i" -lt "$secs" ]; do
        docker info > /dev/null 2>&1 && return 0
        sleep 1
        i=$((i + 1))
      done
      docker info > /dev/null 2>&1
    }

    if ! docker info > /dev/null 2>&1; then
      if command -v service > /dev/null 2>&1; then
        sudo service docker start > /dev/null 2>&1 || true
        wait_docker 5 || true
      fi
      if ! docker info > /dev/null 2>&1 && command -v systemctl > /dev/null 2>&1; then
        sudo systemctl start docker > /dev/null 2>&1 || true
        wait_docker 5 || true
      fi
      if ! docker info > /dev/null 2>&1 && command -v dockerd > /dev/null 2>&1; then
        sudo sh -c "nohup dockerd > /tmp/torpor-dockerd.log 2>&1 < /dev/null &" || true
        wait_docker 15 || true
      fi
    fi
    docker info > /dev/null 2>&1
  '
}

sbx_create_reusable() {
  local aot="$1" label=""
  label="$(sbx_shape_label "$SBX_CPUS" "$SBX_MEMORY_MIB")"
  echo "$SBX_SCRIPT_NAME: creating reusable sandbox $SBX_NAME ($label, linux/amd64, ttl $SBX_TTL)" >&2
  sbx_create "$aot"
  sbx_write_owner_marker
}

# Reuses an existing sandbox named SBX_NAME (when SBX_REUSE=1) or creates a fresh one.
sbx_acquire() {
  local aot="$1" attempt=0 effective_ttl=0 expected_id="" prev_status="" prev_ttl_paused=0
  local prev_ttl_note="" owner_file_q="" owner_out="" owner_rc=0 marker_state="" owner_val=""
  local raw_tail="" raw_val="" owner_diag="missing"
  local ttl_rc=0 active_rc=0 clean_paths_cmd="" entry=""

  [ -n "$SBX_NAME" ] || sbx_fail "SBX_NAME must be set before sbx_acquire."
  if [[ ! "$SBX_TTL_TOTAL" =~ ^[0-9]+$ ]] || [ "$SBX_TTL_TOTAL" -le 0 ]; then
    sbx_fail "SBX_TTL_TOTAL must be greater than zero before sbx_acquire."
  fi
  if [ "${#SBX_SHAPE[@]}" -eq 0 ] || [ "$SBX_CPUS" -le 0 ] || [ "$SBX_MEMORY_MIB" -le 0 ]; then
    sbx_fail "SBX_SHAPE must be set via sbx_size_shape before sbx_acquire."
  fi

  if [ "$SBX_REUSE" != 1 ]; then
    sbx_create "$aot"
    return 0
  fi

  sbx_validate_reuse_config
  [ "$SBX_PREFLIGHT_DONE" = 1 ] || sbx_preflight
  sbx_lookup_sandbox "$SBX_NAME" || sbx_fail "could not inspect cloud sandbox '$SBX_NAME'."

  if [ "$SBX_FOUND" = 1 ]; then
    expected_id="$SBX_EXISTING_ID"
    sbx_validate_reused_entry "$expected_id"

    # Wait briefly if a previous run just requested stop/start.
    while [ "$SBX_EXISTING_STATUS" = "stopping" ] || [ "$SBX_EXISTING_STATUS" = "starting" ]; do
      attempt=$((attempt + 1))
      if [ "$attempt" -gt 24 ]; then
        sbx_fail "reusable sandbox '$SBX_NAME' ($SBX_EXISTING_ID) stayed in state '$SBX_EXISTING_STATUS'; remove it with: sbx --cloud rm --force $SBX_NAME"
      fi
      sbx_pause 5
      sbx_lookup_sandbox "$SBX_NAME" || sbx_fail "could not inspect cloud sandbox '$SBX_NAME'."
      [ "$SBX_FOUND" = 1 ] || break
      sbx_validate_reused_entry "$expected_id"
    done
  fi

  if [ "$SBX_FOUND" = 1 ]; then
    case "$SBX_EXISTING_STATUS" in
      running | stopped) ;;
      *)
        sbx_fail "reusable sandbox '$SBX_NAME' ($SBX_EXISTING_ID) is in unexpected state '$SBX_EXISTING_STATUS'; remove it with: sbx --cloud rm --force $SBX_NAME"
        ;;
    esac

    prev_status="$SBX_EXISTING_STATUS"
    prev_ttl_paused="$SBX_EXISTING_TTL_PAUSED"
    prev_ttl_note="TTL paused"
    if [ "$SBX_EXISTING_HAS_EXPIRY" = 1 ]; then
      prev_ttl_note="${SBX_EXISTING_REMAINING}s TTL left"
    fi

    # Set SBX_REUSED before SBX_SANDBOX; keep SBX_CLAIMED=0 and SBX_READY=0 until ownership and
    # inactive ~/run.pid are verified so cleanup never stops or mutates an unverified running
    # sandbox (it only stops a sandbox that we ourselves woke). A stopped sandbox that fails the
    # ownership marker check below is intentionally cleared and left unstopped with a manual
    # `sbx --cloud stop` hint so we never mutate an unowned sandbox.
    SBX_REUSED=1
    SBX_CLAIMED=0
    SBX_READY=0
    SBX_SANDBOX="$expected_id"

    echo "$SBX_SCRIPT_NAME: reusing $SBX_NAME ($SBX_SANDBOX, was $prev_status, $prev_ttl_note)" >&2
    if [ "$prev_status" = "stopped" ]; then
      SBX_WOKE=1
      sbx_remote "true" || sbx_fail "could not wake reusable sandbox $SBX_NAME ($SBX_SANDBOX)."
    fi

    # Verify ownership before mutating TTL, Docker, processes, or any files under $HOME.
    # A trailing END sentinel preserves any extra trailing newlines inside the marker file.
    owner_file_q="$(sbx_sh_quote "$SBX_OWNER_FILE")"
    owner_out="$(sbx_remote "if [ -f ~/$owner_file_q ]; then printf 'PRESENT\n'; cat ~/$owner_file_q && printf 'END'; else printf 'MISSING\n'; fi")" || owner_rc=$?
    if [ "$owner_rc" -ne 0 ]; then
      sbx_fail "could not read ownership marker ~/$SBX_OWNER_FILE in reusable sandbox '$SBX_NAME' ($SBX_SANDBOX)." 1
    fi

    marker_state="${owner_out%%$'\n'*}"
    raw_tail=""
    raw_val=""
    owner_val=""
    owner_diag="missing"
    if [ "$marker_state" = "PRESENT" ]; then
      raw_tail="${owner_out#*$'\n'}"
      if [ "$owner_out" = "PRESENT" ] || [ "${raw_tail%END}" = "$raw_tail" ]; then
        sbx_fail "truncated ownership marker response from reusable sandbox '$SBX_NAME' ($SBX_SANDBOX)." 1
      fi
      raw_val="${raw_tail%END}"
      owner_val="${raw_val%$'\n'}"
    elif [ "$owner_out" != "MISSING" ]; then
      sbx_fail "unexpected ownership marker response from reusable sandbox '$SBX_NAME' ($SBX_SANDBOX)." 1
    fi

    if [ "$marker_state" = "PRESENT" ] && [ -z "$owner_val" ]; then
      owner_diag="empty"
    elif [ -n "$owner_val" ]; then
      owner_diag="$owner_val"
    fi

    if [ "$marker_state" != "PRESENT" ] || [ "$owner_val" != "$SBX_OWNER_VALUE" ]; then
      sbx_clear_reuse_state
      if [ "$prev_status" = "stopped" ]; then
        sbx_fail "reusable sandbox '$SBX_NAME' ($expected_id) lacks expected ownership marker ~/$SBX_OWNER_FILE (got '$owner_diag'); refusing to modify it. Stop it with 'sbx --cloud stop $expected_id' or remove it with 'sbx --cloud rm --force $SBX_NAME'." 2
      fi
      sbx_fail "reusable sandbox '$SBX_NAME' ($expected_id) lacks expected ownership marker ~/$SBX_OWNER_FILE (got '$owner_diag'); refusing to modify it. Remove it first with: sbx --cloud rm --force $SBX_NAME" 2
    fi

    # Refuse to disturb a sandbox that still has an active run (e.g. from another host).
    active_rc=0
    # shellcheck disable=SC2016 # expands inside the sandbox
    sbx_remote '
      if [ -f ~/run.pid ]; then
        pid="$(cat ~/run.pid 2> /dev/null || true)"
        case "$pid" in
          "" | *[!0-9]*) exit 0 ;;
          *)
            if [ "$pid" -gt 1 ] && kill -0 "$pid" 2> /dev/null; then
              exit 10
            fi
            ;;
        esac
      fi
    ' || active_rc=$?
    if [ "$active_rc" -eq 10 ]; then
      sbx_clear_reuse_state
      sbx_fail "reusable sandbox '$SBX_NAME' ($expected_id) already has an active run (~/run.pid is alive); refusing to kill it. Wait for it to finish before reusing." 2
    elif [ "$active_rc" -ne 0 ]; then
      # Keep SBX_WOKE intact so a sandbox we woke is suspended without running remote cleanup;
      # a pre-existing running sandbox (SBX_WOKE=0) is left untouched.
      SBX_CLAIMED=0
      SBX_READY=0
      sbx_fail "could not check ~/run.pid in reusable sandbox '$SBX_NAME' ($expected_id)." 1
    fi

    # Ownership and inactivity verified: cleanup may now clean and suspend this sandbox.
    SBX_CLAIMED=1
    SBX_READY=1

    ttl_rc=0
    sbx_ensure_ttl "$expected_id" "$prev_ttl_paused" || ttl_rc=$?
    if [ "$ttl_rc" -eq 10 ]; then
      sbx_create_reusable "$aot"
      return 0
    elif [ "$ttl_rc" -ne 0 ]; then
      exit "$ttl_rc"
    fi

    effective_ttl="$SBX_TTL_TOTAL"
    if [ "$SBX_EXISTING_TTL_PAUSED" = 0 ] && [ "$SBX_EXISTING_HAS_EXPIRY" = 1 ] \
      && [ "$SBX_EXISTING_REMAINING" -gt 0 ] \
      && [ "$SBX_EXISTING_REMAINING" -lt "$effective_ttl" ]; then
      effective_ttl="$SBX_EXISTING_REMAINING"
    fi
    sbx_compute_deadline "$effective_ttl"

    if ! sbx_ensure_docker; then
      sbx_fail "Docker is unavailable in reused sandbox $SBX_NAME ($SBX_SANDBOX) after restart; remove it with: sbx --cloud rm --force $SBX_NAME"
    fi

    sbx_remote_cleanup_run \
      || sbx_fail "could not clean lingering run state in $SBX_NAME ($SBX_SANDBOX)."

    for entry in "${SBX_INTERNAL_CLEAN_PATHS[@]}" ${SBX_REUSE_CLEAN_PATHS[@]+"${SBX_REUSE_CLEAN_PATHS[@]}"}; do
      clean_paths_cmd+=" ~/$entry"
    done
    if [ -n "$clean_paths_cmd" ]; then
      sbx_remote "rm -rf$clean_paths_cmd" \
        || sbx_fail "could not clean previous run files in $SBX_NAME ($SBX_SANDBOX)."
    fi
    return 0
  fi

  sbx_create_reusable "$aot"
}

sbx_upload_tree() {
  local commit="$1" tree="$2"

  [[ "$tree" =~ ^[A-Za-z0-9._-]+$ ]] || sbx_fail "invalid tree name '$tree'."
  git -C "$SBX_ROOT" archive --format=tar.gz -o "$SBX_STAGING/$tree.tar.gz" "$commit" \
    || sbx_fail "could not archive $commit."
  sbx --cloud cp "$SBX_STAGING/$tree.tar.gz" "$SBX_SANDBOX:/home/agent/$tree.tar.gz" > /dev/null < /dev/null \
    || sbx_fail "could not upload the source to $SBX_SANDBOX."
  SBX_UPLOADED_TREES+=("$tree")
}

sbx_setup_sandbox() {
  local sdk_version="$1" runtime_channel="$2" aot="$3" extra_setup="${4:-}"
  local unpack_commands="" tree="" setup_output=""

  if [ "${#SBX_UPLOADED_TREES[@]}" -gt 0 ]; then
    for tree in "${SBX_UPLOADED_TREES[@]}"; do
      unpack_commands+="mkdir -p ~/$tree && tar xzf ~/$tree.tar.gz -C ~/$tree && rm -f ~/$tree.tar.gz"$'\n'
    done
  fi

  # The image (Docker Hardened Images, Debian) lacks hostname and logger, which some dpkg
  # post-install scripts call; install them first when missing. On a reused sandbox, skip apt-get
  # and dotnet-install.sh when the requested SDK, runtime channel, and AOT packages are already
  # present. On any setup failure the EXIT trap dumps the log.
  setup_output="$(
    sbx_remote "
      set -e
      setup_log=/tmp/torpor-setup.log
      trap 'code=\$?; if [ \$code -ne 0 ] && [ -f \"\$setup_log\" ]; then cat \"\$setup_log\" >&2; fi' EXIT
      {
        mkdir -p ~/results
        $unpack_commands
        apt_updated=0
        have_base=1
        command -v hostname > /dev/null 2>&1 || have_base=0
        command -v logger > /dev/null 2>&1 || have_base=0
        command -v curl > /dev/null 2>&1 || have_base=0
        dpkg-query -W -f='\${Status}\n' ca-certificates 2> /dev/null | grep -qx 'install ok installed' || have_base=0
        dpkg-query -W -f='\${Package} \${Status}\n' 2> /dev/null | grep -Eq '^libicu[0-9]+ install ok installed\$' || have_base=0
        if [ \"\$have_base\" = 0 ]; then
          sudo apt-get update -qq || true
          apt_updated=1
          sudo DEBIAN_FRONTEND=noninteractive apt-get \
            -o Dpkg::Options::=--force-confdef -o Dpkg::Options::=--force-confold \
            install -y -qq hostname bsdutils
          icu=\$(apt-cache search --names-only '^libicu[0-9]+\$' | cut -d ' ' -f 1 | sort -V | tail -n 1)
          sudo DEBIAN_FRONTEND=noninteractive apt-get \
            -o Dpkg::Options::=--force-confdef -o Dpkg::Options::=--force-confold \
            install -y -qq curl ca-certificates \"\$icu\"
          base_action=installed
        else
          base_action=skipped
        fi
        have_sdk=0
        if [ -x ~/.dotnet/dotnet ] && ~/.dotnet/dotnet --list-sdks 2> /dev/null | awk '{print \$1}' | grep -qxF '$sdk_version'; then
          have_sdk=1
        fi
        have_runtime=0
        if [ -x ~/.dotnet/dotnet ] && ~/.dotnet/dotnet --list-runtimes 2> /dev/null | awk -v ch='$runtime_channel.' '\$1 == \"Microsoft.NETCore.App\" && index(\$2, ch) == 1 { found = 1 } END { exit !found }'; then
          have_runtime=1
        fi
        if [ \"\$have_sdk\" = 0 ] || [ \"\$have_runtime\" = 0 ]; then
          curl -fsSL '$SBX_DOTNET_INSTALL_URL' -o /tmp/dotnet-install.sh
          actual_sha256=\$(sha256sum /tmp/dotnet-install.sh | awk '{print \$1}')
          if [ \"\$actual_sha256\" != '$SBX_DOTNET_INSTALL_SHA256' ]; then
            {
              echo '$SBX_SCRIPT_NAME: $SBX_DOTNET_INSTALL_URL SHA-256 mismatch (failing closed).'
              echo 'Expected: $SBX_DOTNET_INSTALL_SHA256'
              echo \"Actual:   \$actual_sha256\"
              echo 'Inspect the upstream script, update SBX_DOTNET_INSTALL_SHA256 in scripts/lib/sbx-cloud.sh, and see CONTRIBUTING.md.'
            } >&2
            rm -f /tmp/dotnet-install.sh
            exit 1
          fi
          if [ \"\$have_sdk\" = 0 ]; then
            bash /tmp/dotnet-install.sh --version '$sdk_version' --install-dir ~/.dotnet
          fi
          if [ \"\$have_runtime\" = 0 ]; then
            bash /tmp/dotnet-install.sh --channel '$runtime_channel' --runtime dotnet --install-dir ~/.dotnet
          fi
          rm -f /tmp/dotnet-install.sh
          dotnet_action=\"installed(sdk=\$((1 - have_sdk)),rt=\$((1 - have_runtime)))\"
        else
          dotnet_action=skipped
        fi
        if [ '$aot' = 1 ]; then
          have_aot=1
          dpkg-query -W -f='\${Status}\n' clang 2> /dev/null | grep -qx 'install ok installed' || have_aot=0
          dpkg-query -W -f='\${Status}\n' zlib1g-dev 2> /dev/null | grep -qx 'install ok installed' || have_aot=0
          if [ \"\$have_aot\" = 0 ]; then
            if [ \"\$apt_updated\" = 0 ]; then
              sudo apt-get update -qq || true
            fi
            sudo DEBIAN_FRONTEND=noninteractive apt-get \
              -o Dpkg::Options::=--force-confdef -o Dpkg::Options::=--force-confold \
              install -y -qq --no-install-recommends clang zlib1g-dev
            aot_action=installed
          else
            aot_action=skipped
          fi
        else
          aot_action=not-requested
        fi
        $extra_setup
        docker info
      } > \"\$setup_log\" 2>&1
      rm -f \"\$setup_log\"
      echo \"SBX_SETUP: mode=$([ "$SBX_REUSED" = 1 ] && echo reuse || echo create) base=\$base_action dotnet=\$dotnet_action aot=\$aot_action\"
    "
  )" || sbx_fail "could not set up $SBX_SANDBOX (packages, .NET or Docker)."

  setup_output="$(sed -n 's/^SBX_SETUP: //p' <<< "$setup_output")"
  if [ -n "$setup_output" ]; then
    echo "$SBX_SCRIPT_NAME: setup ($setup_output)" >&2
  fi
}

# Emits the remote atomic exit-file write using SBX_EXIT_MARKER into the generated run.sh.
sbx_emit_exit_line() {
  local var_name="$1" exit_file="$2"

  printf 'echo "%s=$%s" > "%s.tmp" && mv "%s.tmp" "%s"\n' \
    "$SBX_EXIT_MARKER" "$var_name" "$exit_file" "$exit_file" "$exit_file"
}

# Detached inside the sandbox: an exec session may drop during a run of an hour or more. `disown`
# ensures a closed SSH/exec channel never sends SIGHUP to the background runner; `setsid` (when
# available) gives it its own process group so interrupting/reusing can kill the whole tree.
sbx_start_detached() {
  local local_run_script="$1"

  sbx --cloud cp "$local_run_script" "$SBX_SANDBOX:/home/agent/run.sh" > /dev/null < /dev/null \
    || sbx_fail "could not upload the run script to $SBX_SANDBOX."
  sbx_remote "
    chmod +x ~/run.sh
    rm -f ~/run.pgid
    if command -v setsid > /dev/null 2>&1; then
      setsid nohup ~/run.sh > /dev/null 2>&1 < /dev/null &
      pid=\$!
      echo \"\$pid\" > ~/run.pgid
    else
      nohup ~/run.sh > /dev/null 2>&1 < /dev/null &
      pid=\$!
    fi
    echo \"\$pid\" > ~/run.pid
    disown \"\$pid\" 2> /dev/null || disown || true
  " || sbx_fail "could not start the run on $SBX_SANDBOX."
}

sbx_read_exit_file() {
  local exit_file="$1" raw=""

  # shellcheck disable=SC2016 # $exit_file expands inside the remote shell
  raw="$(
    sbx_patiently sbx_remote "if [ -f $exit_file ]; then cat $exit_file; fi" 2> /dev/null \
      | sed -n "s/^${SBX_EXIT_MARKER}=\\([0-9]\\{1,3\\}\\)\$/\\1/p"
  )" || true
  raw="${raw%%$'\n'*}"

  if [[ "$raw" =~ ^[0-9]+$ ]] && [ "$raw" -le 255 ]; then
    SBX_RUN_STATUS="$raw"
    return 0
  fi

  return 1
}

sbx_poll_until_done() {
  local poll_seconds="$1" exit_file="$2" progress_cmd="$3"
  local failed_polls=0 state=""

  SBX_RUN_STATUS=""
  SBX_RUN_ENDED=0
  SBX_TIMED_OUT=0

  while [ -z "$SBX_RUN_STATUS" ]; do
    sbx_pause "$poll_seconds"

    state="$(
      sbx_remote "if [ -f $exit_file ]; then echo TORPOR_STATE=done;
        elif [ -f ~/run.pid ] && kill -0 \"\$(cat ~/run.pid 2> /dev/null)\" 2> /dev/null; then echo TORPOR_STATE=running;
        else echo TORPOR_STATE=stopped; fi" 2> /dev/null | sed -n 's/^TORPOR_STATE=//p' || true
    )"
    state="${state%%$'\n'*}"

    case "$state" in
      done)
        if sbx_read_exit_file "$exit_file"; then
          SBX_RUN_ENDED=1
        else
          echo "$SBX_SCRIPT_NAME: could not read the run's exit status; treating it as failed." >&2
          SBX_RUN_STATUS=1
        fi
        ;;
      running)
        failed_polls=0
        sbx_remote "$progress_cmd" 2> /dev/null | cut -c1-160 >&2 || true
        ;;
      stopped)
        # Re-check the exit file in case the process exited between the first check and kill -0.
        if sbx_read_exit_file "$exit_file"; then
          SBX_RUN_ENDED=1
        else
          echo "$SBX_SCRIPT_NAME: the run stopped without an exit status (killed?); fetching its log." >&2
          SBX_RUN_STATUS=5
        fi
        ;;
      *)
        failed_polls=$((failed_polls + 1))
        [ "$failed_polls" -lt 5 ] || sbx_fail "lost contact with $SBX_SANDBOX (deleted by its TTL?)."
        ;;
    esac

    if [ -z "$SBX_RUN_STATUS" ] && [ "$(date +%s)" -ge "$SBX_DEADLINE" ]; then
      # Re-check once right at deadline before declaring timeout.
      if sbx_read_exit_file "$exit_file"; then
        SBX_RUN_ENDED=1
      else
        SBX_TIMED_OUT=1
        break
      fi
    fi
  done
}

# Extracts the returned archive into a fresh empty staging directory before publishing it to
# destination, stripping ownership and refusing symlinks, hardlinks, special files and `..` paths.
sbx_unpack_tarball() {
  local tarball="$1" destination="$2" listing="" paths="" line="" path="" unpack_dir="" bad=""

  if [ -e "$destination" ]; then
    echo "$SBX_SCRIPT_NAME: $destination already exists; refusing to overwrite." >&2
    return 1
  fi

  listing="$(tar -tvzf "$tarball")" || {
    echo "$SBX_SCRIPT_NAME: could not inspect the downloaded results archive." >&2
    return 1
  }

  while IFS= read -r line; do
    [ -n "$line" ] || continue
    if [[ ! "$line" =~ ^[-d] ]]; then
      echo "$SBX_SCRIPT_NAME: refusing non-regular entry in downloaded archive: $line" >&2
      return 1
    fi
  done <<< "$listing"

  paths="$(tar -tzf "$tarball")" || {
    echo "$SBX_SCRIPT_NAME: could not list paths in the downloaded results archive." >&2
    return 1
  }

  while IFS= read -r path; do
    [ -n "$path" ] || continue
    if [[ "$path" == /* ]] || [ "$path" = ".." ] || [[ "$path" == ../* ]] \
      || [[ "$path" == */../* ]] || [[ "$path" == */.. ]]; then
      echo "$SBX_SCRIPT_NAME: refusing unsafe path in downloaded archive: $path" >&2
      return 1
    fi
  done <<< "$paths"

  unpack_dir="$(mktemp -d "$SBX_STAGING/unpack.XXXXXX")"
  if ! tar --no-same-owner -xzf "$tarball" -C "$unpack_dir"; then
    rm -rf "$unpack_dir"
    echo "$SBX_SCRIPT_NAME: could not unpack the results into $destination." >&2
    return 1
  fi

  bad="$(
    find "$unpack_dir" \( ! -type f ! -type d -o -type f -links +1 \) -print 2> /dev/null || true
  )"
  if [ -n "$bad" ]; then
    rm -rf "$unpack_dir"
    echo "$SBX_SCRIPT_NAME: refusing links or special files in unpacked results: $bad" >&2
    return 1
  fi

  chmod 755 "$unpack_dir"
  mkdir -p "$(dirname "$destination")"
  if ! mv "$unpack_dir" "$destination"; then
    rm -rf "$unpack_dir"
    echo "$SBX_SCRIPT_NAME: could not place the results in $destination." >&2
    return 1
  fi
}

sbx_download_results() {
  local destination="$1" prepare_cmd="${2:-}"
  local package_cmd="
    mkdir -p ~/results
    $prepare_cmd
    tar czf ~/results.tar.gz -C ~/results .
  "

  if ! sbx_patiently sbx_remote "$package_cmd"; then
    echo "$SBX_SCRIPT_NAME: could not package the results in the sandbox." >&2
    return 1
  fi

  if ! sbx_patiently sbx --cloud cp "$SBX_SANDBOX:/home/agent/results.tar.gz" "$SBX_STAGING/results.tar.gz" \
    > /dev/null < /dev/null; then
    echo "$SBX_SCRIPT_NAME: could not download the results." >&2
    return 1
  fi

  sbx_unpack_tarball "$SBX_STAGING/results.tar.gz" "$destination"
}

sbx_collect_results() {
  local destination="$1" prepare_cmd="${2:-}"

  if [ "$SBX_TIMED_OUT" = 1 ]; then
    if sbx_download_results "$destination" "$prepare_cmd"; then
      sbx_fail "the --ttl of $SBX_TTL elapsed before the run ended (logs copied to $destination); rerun with a longer --ttl."
    fi

    sbx_fail "the --ttl of $SBX_TTL elapsed before the run ended; rerun with a longer --ttl."
  fi

  sbx_download_results "$destination" "$prepare_cmd" || exit 1
}
