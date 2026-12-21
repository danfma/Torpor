#!/usr/bin/env bash
# Shared cloud sandbox runner sourced by scripts/test-cloud.sh and scripts/run-benchmarks-cloud.sh.
# Never executed directly.
#
# Contract:
#   Caller sets before calling into this library:
#     SBX_SCRIPT_NAME  - short caller name used as the stderr/log prefix (e.g. "test-cloud").
#     SBX_ROOT         - absolute path to the git worktree whose commits are archived and tested.
#     SBX_TTL          - positive sandbox duration string (e.g. "1h"), validated by sbx_ttl_seconds.
#     SBX_TTL_TOTAL    - positive integer seconds computed via sbx_ttl_seconds "$SBX_TTL".
#     SBX_NAME         - unique sandbox name assigned by the caller before sbx_install_traps/sbx_create.
#     SBX_REUSE        - optional: set to 1 to reuse/suspend SBX_NAME instead of removing it.
#
#   Required call order:
#     1. sbx_ttl_seconds / sbx_size_shape   (validate TTL and shape arguments)
#     2. sbx_install_traps                  (allocate temp staging and register cleanup traps)
#     3. sbx_preflight                      (verify sbx CLI + login BEFORE printing "creating ...")
#     4. sbx_acquire <aot>                  (or sbx_create <aot> for throwaway callers)
#     5. sbx_upload_tree <commit> <tree>    (archive and upload one or more trees)
#     6. sbx_setup_sandbox <sdk> <rt> <aot> [extra_setup]
#                                           (untar uploaded trees, install missing apt/dotnet/AOT tools)
#     7. sbx_mark_ready                     (for SBX_REUSE=1: switch cleanup from rm to stop)
#     8. sbx_start_detached <run.sh>        (run script MUST end by calling sbx_emit_exit_line)
#     9. sbx_poll_until_done <poll_s> <exit_file> <progress_cmd>
#    10. sbx_collect_results <dest> [prepare_cmd]
#
#   Outputs written by library functions:
#     sbx_size_shape:       SBX_SHAPE, SBX_CPUS, SBX_MEMORY_MIB
#     sbx_install_traps:    SBX_STAGING
#     sbx_preflight:        SBX_PREFLIGHT_DONE
#     sbx_create:           SBX_DEADLINE, SBX_CREATING, SBX_SANDBOX, SBX_WOKE
#     sbx_acquire:          SBX_DEADLINE, SBX_CREATING, SBX_SANDBOX, SBX_REUSED, SBX_READY, SBX_WOKE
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
SBX_TTL_TOTAL="${SBX_TTL_TOTAL:-0}"
SBX_NAME="${SBX_NAME:-}"
SBX_REUSE="${SBX_REUSE:-0}"
SBX_REUSE_MIN_TTL_SECONDS="${SBX_REUSE_MIN_TTL_SECONDS:-900}"
SBX_SANDBOX="${SBX_SANDBOX:-}"
SBX_CREATING="${SBX_CREATING:-0}"
SBX_REUSED="${SBX_REUSED:-0}"
SBX_READY="${SBX_READY:-0}"
SBX_WOKE="${SBX_WOKE:-0}"
SBX_PREFLIGHT_DONE="${SBX_PREFLIGHT_DONE:-0}"
SBX_STAGING="${SBX_STAGING:-}"
SBX_DEADLINE="${SBX_DEADLINE:-0}"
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
  local name="$1"

  if [ -z "$name" ] || [[ ! "$name" =~ ^[A-Za-z0-9][A-Za-z0-9._-]*$ ]]; then
    sbx_fail "--reuse takes a sandbox name matching ^[A-Za-z0-9][A-Za-z0-9._-]*$." 2
  fi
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
if not isinstance(status, str) or any(ch in status for ch in "\r\n"):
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

has_expiry = 0
remaining = 0
if isinstance(expires_raw, str) and expires_raw:
    try:
        dt = datetime.datetime.fromisoformat(expires_raw.replace("Z", "+00:00"))
        if dt.tzinfo is None:
            dt = dt.replace(tzinfo=datetime.timezone.utc)
        now = datetime.datetime.now(datetime.timezone.utc)
        remaining = int((dt - now).total_seconds())
        has_expiry = 1
    except Exception:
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

# shellcheck disable=SC2329 # called through sbx_patiently
sbx_sandbox_stopping_or_stopped() {
  sbx_lookup_sandbox "$SBX_NAME" 2> /dev/null || return 1
  [ "$SBX_FOUND" = 1 ] || return 1
  [ -z "$SBX_SANDBOX" ] || [ "$SBX_EXISTING_ID" = "$SBX_SANDBOX" ] || return 1
  case "$SBX_EXISTING_STATUS" in
    stopping | stopped) return 0 ;;
    *) return 1 ;;
  esac
}

# Best-effort stop of any lingering ~/run.pid process tree and removal of leftover containers
# (preserving pulled Docker images such as postgres:18-alpine).
sbx_remote_cleanup_run() {
  # shellcheck disable=SC2016 # expands inside the sandbox
  sbx_remote '
    if [ -f ~/run.pid ]; then
      pid="$(cat ~/run.pid 2> /dev/null || true)"
      case "$pid" in
        "" | *[!0-9]*) ;;
        *)
          if kill -0 "$pid" 2> /dev/null; then
            pgid="$(ps -o pgid= -p "$pid" 2> /dev/null | tr -d " " || true)"
            if [ "$pgid" = "$pid" ]; then
              kill -TERM -- "-$pid" 2> /dev/null || true
            else
              if command -v pkill > /dev/null 2>&1; then
                pkill -TERM -P "$pid" 2> /dev/null || true
              fi
              kill -TERM "$pid" 2> /dev/null || true
            fi
            sleep 1
            if kill -0 "$pid" 2> /dev/null; then
              if [ "$pgid" = "$pid" ]; then
                kill -KILL -- "-$pid" 2> /dev/null || true
              else
                if command -v pkill > /dev/null 2>&1; then
                  pkill -KILL -P "$pid" 2> /dev/null || true
                fi
                kill -KILL "$pid" 2> /dev/null || true
              fi
            fi
          fi
          ;;
      esac
    fi
    if docker info > /dev/null 2>&1; then
      docker ps -aq | xargs -r docker rm -f > /dev/null 2>&1 || true
    fi
  '
}

# Removal is confirmed only by a listing that succeeds and shows neither the name nor the ID: sbx 0.55
# reports success when removing an unknown ID, so a successful rm proves nothing.
# shellcheck disable=SC2329 # called through sbx_patiently
sbx_sandbox_absent() {
  local listing json_array='^[[:space:]]*\['

  listing="$(sbx --cloud ls --format json 2> /dev/null < /dev/null)" || return 1
  [[ "$listing" =~ $json_array ]] || return 1

  if grep -qF "\"$SBX_NAME\"" <<< "$listing"; then
    return 1
  fi

  ! { [ -n "$SBX_SANDBOX" ] && grep -qF "\"$SBX_SANDBOX\"" <<< "$listing"; }
}

# shellcheck disable=SC2329 # installed via sbx_install_traps
sbx_cleanup() {
  local status=$? target="$SBX_SANDBOX"

  # A second Ctrl+C must not interrupt the cleanup.
  trap '' INT TERM HUP

  # By name when create was interrupted before it reported the ID.
  if [ -z "$target" ] && [ "$SBX_CREATING" = 1 ]; then
    target="$SBX_NAME"
  fi

  # A reusable sandbox that became ready/reused is suspended (stopped) so idle compute stops
  # billing while preserving SDK/NuGet/Docker images and the sandbox ID. A sandbox that failed
  # before becoming usable is removed instead.
  if [ "$SBX_REUSE" = 1 ] && [ "$SBX_READY" = 1 ] && [ -n "$target" ]; then
    if [ "$SBX_WOKE" = 1 ]; then
      sbx_remote_cleanup_run > /dev/null 2>&1 || true
    fi

    if ! sbx_sandbox_stopping_or_stopped; then
      sbx_patiently sbx_stop_sandbox "$target" || true
    fi

    if ! sbx_patiently sbx_sandbox_stopping_or_stopped; then
      echo "$SBX_SCRIPT_NAME: could not confirm that sandbox $SBX_NAME (${SBX_SANDBOX:-no ID reported}) is stopping or stopped; stop it now: sbx --cloud stop ${SBX_SANDBOX:-$SBX_NAME} (or remove: sbx --cloud rm --force ${SBX_SANDBOX:-$SBX_NAME})" >&2
      status=4
    fi
  elif [ -n "$target" ]; then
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
  sbx --cloud ls --format json > /dev/null 2>&1 < /dev/null \
    || sbx_fail "could not list cloud sandboxes (check 'sbx login')."
  SBX_PREFLIGHT_DONE=1
}

sbx_create() {
  local aot="$1" host margin created sandbox_matches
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
  margin=$((SBX_TTL_TOTAL / 5))
  if [ "$margin" -gt 120 ]; then
    margin=120
  fi
  SBX_DEADLINE=$(($(date +%s) + SBX_TTL_TOTAL - margin))

  SBX_CREATING=1
  created="$(
    sbx --cloud create --name "$SBX_NAME" --image-ref "$SBX_CLOUD_IMAGE" "${SBX_SHAPE[@]}" \
      --platform linux/amd64 --ttl "$SBX_TTL" --on-timeout delete --no-progress --no-input \
      "${network[@]}" < /dev/null
  )" || sbx_fail "sbx could not create the sandbox."

  sandbox_matches="$(grep -oE 'sbx_[a-z0-9]+' <<< "$created" || true)"
  SBX_SANDBOX="${sandbox_matches%%$'\n'*}"
  [ -n "$SBX_SANDBOX" ] || sbx_fail "sbx did not report a sandbox ID."
  SBX_WOKE=1
}

sbx_mark_ready() {
  SBX_READY=1
}

sbx_compute_deadline() {
  local effective_ttl="$1" margin

  margin=$((effective_ttl / 5))
  if [ "$margin" -gt 120 ]; then
    margin=120
  fi
  SBX_DEADLINE=$(($(date +%s) + effective_ttl - margin))
}

sbx_ensure_docker() {
  sbx_remote '
    set -e
    if ! docker info > /dev/null 2>&1; then
      if command -v service > /dev/null 2>&1; then
        sudo service docker start > /dev/null 2>&1 || true
      fi
      if ! docker info > /dev/null 2>&1 && command -v systemctl > /dev/null 2>&1; then
        sudo systemctl start docker > /dev/null 2>&1 || true
      fi
      if ! docker info > /dev/null 2>&1 && command -v dockerd > /dev/null 2>&1; then
        sudo sh -c "nohup dockerd > /tmp/torpor-dockerd.log 2>&1 < /dev/null &" || true
      fi
      for _ in 1 2 3 4 5 6 7 8 9 10 11 12 13 14 15; do
        docker info > /dev/null 2>&1 && break
        sleep 1
      done
    fi
    docker info > /dev/null 2>&1
  '
}

# Reuses an existing sandbox named SBX_NAME (when SBX_REUSE=1) or creates a fresh one.
sbx_acquire() {
  local aot="$1" size="$2" ttl_go="" attempt=0 effective_ttl=0

  [ -n "$SBX_NAME" ] || sbx_fail "SBX_NAME must be set before sbx_acquire."
  if [ "$SBX_REUSE" != 1 ]; then
    sbx_create "$aot"
    return 0
  fi

  [ "$SBX_PREFLIGHT_DONE" = 1 ] || sbx_preflight
  sbx_lookup_sandbox "$SBX_NAME" || sbx_fail "could not inspect cloud sandbox '$SBX_NAME'."

  if [ "$SBX_FOUND" = 1 ]; then
    if [ "$SBX_EXISTING_CPUS" != "$SBX_CPUS" ] || [ "$SBX_EXISTING_MEMORY_MIB" != "$SBX_MEMORY_MIB" ]; then
      sbx_fail "reusable sandbox '$SBX_NAME' ($SBX_EXISTING_ID) is $(sbx_shape_label "$SBX_EXISTING_CPUS" "$SBX_EXISTING_MEMORY_MIB"), not $size ($(sbx_shape_label "$SBX_CPUS" "$SBX_MEMORY_MIB")); remove it first with: sbx --cloud rm --force $SBX_NAME" 2
    fi

    if [ -n "$SBX_EXISTING_IMAGE" ] && [ "$SBX_EXISTING_IMAGE" != "$SBX_CLOUD_IMAGE" ]; then
      echo "$SBX_SCRIPT_NAME: warning: reusable sandbox '$SBX_NAME' ($SBX_EXISTING_ID) uses image $SBX_EXISTING_IMAGE (current pin: $SBX_CLOUD_IMAGE)." >&2
    fi

    # Wait briefly if a previous run just requested stop/start.
    while [ "$SBX_EXISTING_STATUS" = "stopping" ] || [ "$SBX_EXISTING_STATUS" = "starting" ]; do
      attempt=$((attempt + 1))
      if [ "$attempt" -gt 24 ]; then
        sbx_fail "reusable sandbox '$SBX_NAME' ($SBX_EXISTING_ID) stayed in state '$SBX_EXISTING_STATUS'; remove it with: sbx --cloud rm --force $SBX_NAME"
      fi
      sbx_pause 5
      sbx_lookup_sandbox "$SBX_NAME" || sbx_fail "could not inspect cloud sandbox '$SBX_NAME'."
      [ "$SBX_FOUND" = 1 ] || break
    done
  fi

  if [ "$SBX_FOUND" = 1 ]; then
    case "$SBX_EXISTING_STATUS" in
      running | stopped) ;;
      *)
        sbx_fail "reusable sandbox '$SBX_NAME' ($SBX_EXISTING_ID) is in unexpected state '$SBX_EXISTING_STATUS'; remove it with: sbx --cloud rm --force $SBX_NAME"
        ;;
    esac

    # A stopped sandbox reports ttl_paused=true with no expires_at until woken; check/extend TTL
    # before waking when already running, and right after waking when paused.
    if [ "$SBX_EXISTING_TTL_PAUSED" = 0 ] && [ "$SBX_EXISTING_HAS_EXPIRY" = 1 ] \
      && [ "$SBX_EXISTING_REMAINING" -lt "$SBX_REUSE_MIN_TTL_SECONDS" ]; then
      ttl_go="$(sbx_lowercase "$SBX_TTL")"
      echo "$SBX_SCRIPT_NAME: extending TTL of $SBX_NAME ($SBX_EXISTING_ID) by +$ttl_go (${SBX_EXISTING_REMAINING}s left)" >&2
      sbx --cloud ttl "+$ttl_go" "$SBX_EXISTING_ID" > /dev/null < /dev/null || true
      sbx_lookup_sandbox "$SBX_NAME" || sbx_fail "could not re-check TTL for '$SBX_NAME'."
    fi

    if [ "$SBX_FOUND" = 1 ] && [ "$SBX_EXISTING_TTL_PAUSED" = 0 ] \
      && [ "$SBX_EXISTING_HAS_EXPIRY" = 1 ] \
      && [ "$SBX_EXISTING_REMAINING" -lt "$SBX_REUSE_MIN_TTL_SECONDS" ]; then
      echo "$SBX_SCRIPT_NAME: $SBX_NAME ($SBX_EXISTING_ID) has ${SBX_EXISTING_REMAINING}s left (near 24h ceiling); recreating it" >&2
      SBX_SANDBOX="$SBX_EXISTING_ID"
      sbx_patiently sbx_remove_sandbox "$SBX_EXISTING_ID" || true
      if ! sbx_patiently sbx_sandbox_absent; then
        echo "$SBX_SCRIPT_NAME: could not confirm removal of expiring sandbox $SBX_NAME ($SBX_EXISTING_ID); remove it with: sbx --cloud rm --force $SBX_EXISTING_ID" >&2
        SBX_SANDBOX=""
        exit 4
      fi
      SBX_SANDBOX=""
      SBX_FOUND=0
    fi
  fi

  if [ "$SBX_FOUND" = 1 ]; then
    local prev_status="$SBX_EXISTING_STATUS" prev_ttl_note="TTL paused"
    if [ "$SBX_EXISTING_HAS_EXPIRY" = 1 ]; then
      prev_ttl_note="${SBX_EXISTING_REMAINING}s TTL left"
    fi

    SBX_SANDBOX="$SBX_EXISTING_ID"
    SBX_REUSED=1
    SBX_READY=1

    echo "$SBX_SCRIPT_NAME: reusing $SBX_NAME ($SBX_SANDBOX, was $prev_status, $prev_ttl_note)" >&2
    sbx_remote "true" || sbx_fail "could not wake reusable sandbox $SBX_NAME ($SBX_SANDBOX)."
    SBX_WOKE=1

    # Re-read TTL after waking a paused sandbox (expires_at is omitted while stopped).
    if [ "$SBX_EXISTING_TTL_PAUSED" = 1 ] || [ "$SBX_EXISTING_HAS_EXPIRY" = 0 ]; then
      sbx_lookup_sandbox "$SBX_NAME" || sbx_fail "could not re-check TTL for '$SBX_NAME'."
      if [ "$SBX_FOUND" = 1 ] && [ "$SBX_EXISTING_HAS_EXPIRY" = 1 ] \
        && [ "$SBX_EXISTING_REMAINING" -lt "$SBX_REUSE_MIN_TTL_SECONDS" ]; then
        ttl_go="$(sbx_lowercase "$SBX_TTL")"
        echo "$SBX_SCRIPT_NAME: extending TTL of $SBX_NAME ($SBX_SANDBOX) by +$ttl_go (${SBX_EXISTING_REMAINING}s left)" >&2
        sbx --cloud ttl "+$ttl_go" "$SBX_SANDBOX" > /dev/null < /dev/null || true
        sbx_lookup_sandbox "$SBX_NAME" || sbx_fail "could not re-check TTL for '$SBX_NAME'."
      fi

      if [ "$SBX_FOUND" = 1 ] && [ "$SBX_EXISTING_HAS_EXPIRY" = 1 ] \
        && [ "$SBX_EXISTING_REMAINING" -lt "$SBX_REUSE_MIN_TTL_SECONDS" ]; then
        echo "$SBX_SCRIPT_NAME: $SBX_NAME ($SBX_SANDBOX) has ${SBX_EXISTING_REMAINING}s left (near 24h ceiling); recreating it" >&2
        local expiring_id="$SBX_SANDBOX"
        SBX_REUSED=0
        SBX_READY=0
        SBX_WOKE=0
        sbx_patiently sbx_remove_sandbox "$expiring_id" || true
        if ! sbx_patiently sbx_sandbox_absent; then
          echo "$SBX_SCRIPT_NAME: could not confirm removal of expiring sandbox $SBX_NAME ($expiring_id); remove it with: sbx --cloud rm --force $expiring_id" >&2
          SBX_SANDBOX=""
          exit 4
        fi
        SBX_SANDBOX=""
        echo "$SBX_SCRIPT_NAME: creating reusable sandbox $SBX_NAME ($size, linux/amd64, ttl $SBX_TTL)" >&2
        sbx_create "$aot"
        return 0
      fi
    fi

    effective_ttl="$SBX_TTL_TOTAL"
    if [ "$SBX_EXISTING_HAS_EXPIRY" = 1 ] && [ "$SBX_EXISTING_REMAINING" -lt "$effective_ttl" ]; then
      effective_ttl="$SBX_EXISTING_REMAINING"
    fi
    sbx_compute_deadline "$effective_ttl"

    if ! sbx_ensure_docker; then
      sbx_fail "Docker is unavailable in reused sandbox $SBX_NAME ($SBX_SANDBOX) after restart; remove it with: sbx --cloud rm --force $SBX_NAME"
    fi

    sbx_remote_cleanup_run \
      || sbx_fail "could not clean lingering run state in $SBX_NAME ($SBX_SANDBOX)."
    sbx_remote 'rm -rf ~/torpor ~/results ~/results.tar.gz ~/test.exit ~/test.exit.tmp ~/run.sh ~/run.pid' \
      || sbx_fail "could not clean previous run files in $SBX_NAME ($SBX_SANDBOX)."
    return 0
  fi

  echo "$SBX_SCRIPT_NAME: creating reusable sandbox $SBX_NAME ($size, linux/amd64, ttl $SBX_TTL)" >&2
  sbx_create "$aot"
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
        dpkg -s ca-certificates > /dev/null 2>&1 || have_base=0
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
          dpkg -s clang > /dev/null 2>&1 || have_aot=0
          dpkg -s zlib1g-dev > /dev/null 2>&1 || have_aot=0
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
      echo \"SBX_SETUP: base=\$base_action dotnet=\$dotnet_action aot=\$aot_action\"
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
    if command -v setsid > /dev/null 2>&1; then
      setsid nohup ~/run.sh > /dev/null 2>&1 < /dev/null &
    else
      nohup ~/run.sh > /dev/null 2>&1 < /dev/null &
    fi
    pid=\$!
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
