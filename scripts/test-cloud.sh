#!/usr/bin/env bash
# Runs the Torpor Release test suites (including Torpor.Allocations.Tests on net10.0 and net11.0,
# PostgreSQL Testcontainers integration suites) and Native AOT suites inside a Docker cloud sandbox
# (sbx --cloud).
#
# Usage:
#   scripts/test-cloud.sh [options] [-- <dotnet test arguments>]
#
# Options:
#   --size micro|small|medium|large|xl  sandbox shape (default medium: 4 vCPU / 8 GiB).
#   --reuse NAME                        reuse a named cloud sandbox sequentially across runs:
#                                       acquires a local per-name lock, checks image/shape/owner
#                                       marker and live ~/run.pid, wakes a stopped sandbox (same
#                                       ID), skips apt/dotnet install when already present, allows
#                                       dhi.io upfront when created, and stops (suspends) it after
#                                       each run instead of deleting it. Remove it manually with
#                                       `sbx --cloud rm --force NAME` when finished. Fails (exit 2)
#                                       on invalid names, concurrent use, or shape/image/owner
#                                       mismatch.
#   --ttl DURATION                      hard deadline of the sandbox (default 1h); deleted on
#                                       timeout as a safety net. With --reuse, extends TTL when
#                                       under 15m (capped at TTL/2) remain, or recreates it if
#                                       TTL cannot be extended.
#   --repo PATH                         git worktree whose HEAD to test (default this script's
#                                       repository); results go into <PATH>/TestResults/cloud/.
#   --no-aot                            skip the Native AOT suites and clang/zlib1g-dev (and
#                                       dhi.io on throwaway sandboxes).
#   --aot-only                          run only scripts/test-npgsql-aot.sh and scripts/test-aot-spikes.sh.
#   --project PATH                      run `dotnet test --project PATH -c Release` instead of
#                                       building and testing `Torpor.slnx`. Arguments after -- are
#                                       forwarded to `dotnet test`.
#   -h, --help                          print this help and exit.
#
# Pinned vs. floating dependencies (see CONTRIBUTING.md, "Pinned sandbox and test dependencies",
# for rationale and renewal instructions):
#   Pinned:   sbx "shell" kit digest and verified dotnet-install.sh SHA-256 (scripts/lib/sbx-cloud.sh),
#             .NET SDK version (HEAD's global.json), and the PostgreSQL test container image
#             (checked by scripts/check-postgres-image.sh).
#   Floating: Debian/dhi.io apt packages (so CA/distro updates apply across image rebuilds),
#             secondary .NET runtime via --channel (HEAD's .github/workflows/ci.yml
#             SECONDARY_DOTNET_VERSION), and NuGet packages from Directory.Packages.props.
#
# Requires a signed-in sbx ("sbx login"). The sandbox runs on linux/amd64, receives committed HEAD
# via `git archive`, installs HEAD's SDK and CI secondary runtime (when missing), runs Docker for
# PostgreSQL inside the sandbox, and copies logs and TestResults back into
# TestResults/cloud/<sandbox name>/ (or <name>-<timestamp>-<pid>/ with --reuse; git-ignored).
# Throwaway sandboxes are removed on exit, failure, Ctrl+C or hang-up; reusable sandboxes are
# stopped once ready/reused (or removed if initial creation/setup fails).
#
# Exit status: 0 all selected suites passed, 1 local or sandbox failure, 2 bad argument,
# 4 sandbox removal (or stop with --reuse) not confirmed (overrides any other status), 5 suite
# failed inside the sandbox, 129/130/143 hang-up, Ctrl+C or TERM.
set -euo pipefail

script_dir="$(cd "$(dirname "$0")" && pwd)"
SBX_SCRIPT_NAME="test-cloud"
SBX_ROOT="$(cd "$script_dir/.." && pwd)"
SBX_TTL="1h"

# shellcheck source=scripts/lib/sbx-cloud.sh
source "$script_dir/lib/sbx-cloud.sh"

# Explicitly reset lifecycle flags so inherited environment variables cannot hijack this script.
SBX_REUSE=0
SBX_READY=0
SBX_REUSED=0
SBX_WOKE=0
SBX_OWNS_CREATE=0
SBX_LOCK_DIR=""
SBX_OWNER_VALUE="torpor-test-cloud"
SBX_REUSE_CLEAN_PATHS=(torpor results results.tar.gz test.exit test.exit.tmp run.sh run.pid run.pgid)

# Derives the secondary .NET runtime channel from the same explicit source CI uses
# (.github/workflows/ci.yml's SECONDARY_DOTNET_VERSION, falling back to dotnet-version on older refs).
ci_runtime_channel_of() {
  local content matches=""
  content="$(git -C "$SBX_ROOT" show "$1:.github/workflows/ci.yml")" \
    || sbx_fail "could not read .github/workflows/ci.yml from $1."
  matches="$(
    sed -n \
      "s/^[[:space:]]*SECONDARY_DOTNET_VERSION:[[:space:]]*['\"]*\([0-9][0-9]*\.[0-9][0-9]*\)\(\.x\)\{0,1\}['\"]*.*/\1/p" \
      <<< "$content"
  )"

  if [ -z "$matches" ]; then
    matches="$(
      sed -n \
        "s/^[[:space:]]*dotnet-version:[[:space:]]*['\"]*\([0-9][0-9]*\.[0-9][0-9]*\)\(\.x\)\{0,1\}['\"]*.*/\1/p" \
        <<< "$content"
    )"
  fi

  sbx_checked_version "SECONDARY_DOTNET_VERSION in .github/workflows/ci.yml" "$1" "${matches%%$'\n'*}"
}

repo=""
size="medium"
reuse_name=""
aot=1
aot_only=0
project=""
extra_args=()
poll_seconds=15

while [ $# -gt 0 ]; do
  case "$1" in
    --size | --reuse | --ttl | --repo | --project)
      [ $# -ge 2 ] || sbx_usage 2

      case "$1" in
        --size) size="$2" ;;
        --reuse)
          reuse_name="$2"
          SBX_REUSE=1
          ;;
        --ttl) SBX_TTL="$2" ;;
        --repo) repo="$2" ;;
        --project) project="$2" ;;
      esac

      shift 2
      ;;
    --no-aot)
      aot=0
      shift
      ;;
    --aot-only)
      aot_only=1
      shift
      ;;
    -h | --help)
      sbx_usage 0
      ;;
    --)
      shift
      extra_args=("$@")
      break
      ;;
    *)
      sbx_usage 2
      ;;
  esac
done

if [ -n "$repo" ]; then
  [[ "$repo" != -* ]] || sbx_fail "--repo takes a path to a git worktree." 2
  [ -d "$repo" ] || sbx_fail "--repo: '$repo' is not a directory." 2
  SBX_ROOT="$(cd "$repo" && pwd)"
fi

git -C "$SBX_ROOT" rev-parse --is-inside-work-tree > /dev/null 2>&1 \
  || sbx_fail "--repo: '$SBX_ROOT' is not inside a git worktree." 2

if [ "$SBX_REUSE" = 1 ]; then
  sbx_validate_sandbox_name "$reuse_name"
fi

sbx_size_shape "$size"

if [ "$aot_only" = 1 ]; then
  [ "$aot" = 1 ] || sbx_fail "--no-aot and --aot-only cannot be combined." 2
  [ -z "$project" ] || sbx_fail "--project and --aot-only cannot be combined." 2
  [ "${#extra_args[@]}" -eq 0 ] || sbx_fail "extra dotnet test arguments cannot be combined with --aot-only." 2
fi

if [ -n "$project" ]; then
  [[ "$project" != -* ]] || sbx_fail "--project takes a relative path inside the repository." 2
  [ -e "$SBX_ROOT/$project" ] || sbx_fail "--project: '$project' does not exist in $SBX_ROOT." 2
fi

SBX_TTL_TOTAL="$(sbx_ttl_seconds "$SBX_TTL")" || exit 2

if [ -n "$(git -C "$SBX_ROOT" status --porcelain)" ]; then
  echo "test-cloud: uncommitted changes are not tested; the sandbox gets HEAD." >&2
fi

head_commit="$(git -C "$SBX_ROOT" rev-parse --verify HEAD)" || sbx_fail "could not resolve HEAD."

if [ "$aot" = 1 ]; then
  for required_script in scripts/test-npgsql-aot.sh scripts/test-aot-spikes.sh; do
    if ! git -C "$SBX_ROOT" cat-file -e "$head_commit:$required_script" 2> /dev/null; then
      sbx_fail "$head_commit does not contain $required_script; update that branch or rerun with --no-aot." 2
    fi
  done
fi

sdk_version="$(sbx_sdk_version_of "$head_commit")"
runtime_channel="$(ci_runtime_channel_of "$head_commit")"

if [ "$SBX_REUSE" = 1 ]; then
  SBX_NAME="$reuse_name"
  run_dir_name="${SBX_NAME}-$(date -u +%Y%m%d-%H%M%S)-$$"
else
  SBX_NAME="torpor-test-$(date -u +%Y%m%d-%H%M%S)-$$-$RANDOM"
  run_dir_name="$SBX_NAME"
fi

sbx_install_traps
sbx_preflight

if [ "$SBX_REUSE" = 1 ]; then
  sbx_acquire_lock
  echo "test-cloud: acquiring reusable sandbox $SBX_NAME ($size, linux/amd64, ttl $SBX_TTL) for HEAD ${head_commit:0:12}" >&2
else
  echo "test-cloud: creating $SBX_NAME ($size, linux/amd64, ttl $SBX_TTL) for HEAD ${head_commit:0:12}" >&2
fi

sbx_acquire "$aot"
sbx_upload_tree "$head_commit" "torpor"
sbx_setup_sandbox "$sdk_version" "$runtime_channel" "$aot"
sbx_mark_ready

# shellcheck disable=SC2016 # runs inside the sandbox
copy_results_helper='
copy_test_results() {
  mkdir -p "$HOME/results/TestResults"
  if [ -d "$HOME/torpor/TestResults" ]; then
    cp -r "$HOME/torpor/TestResults"/. "$HOME/results/TestResults/"
  fi
  for dir in "$HOME"/torpor/tests/*/bin/Release/*/TestResults "$HOME"/torpor/samples/*/bin/Release/*/TestResults; do
    [ -d "$dir" ] || continue
    tfm_dir="${dir%/TestResults}"
    tfm="${tfm_dir##*/}"
    proj_dir="${tfm_dir%/bin/Release/*}"
    proj="${proj_dir##*/}"
    mkdir -p "$HOME/results/TestResults/$proj/$tfm"
    cp -r "$dir"/. "$HOME/results/TestResults/$proj/$tfm/"
  done
}
'

{
  echo '#!/usr/bin/env bash'
  printf 'name=%q size=%q commit=%q aot=%q aot_only=%q project=%q\n' \
    "$SBX_NAME" "$size" "$head_commit" "$aot" "$aot_only" "$project"
  printf 'arguments=('
  if [ "${#extra_args[@]}" -gt 0 ]; then
    printf '%q ' "${extra_args[@]}"
  fi
  printf ')\n'
  printf '%s\n' "$copy_results_helper"
  cat << 'SCRIPT'
set -uo pipefail
export PATH=$HOME/.dotnet:$PATH
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 HUSKY=0 TESTCONTAINERS_RYUK_DISABLED=true

results="$HOME/results"
mkdir -p "$results"
machine="// Sandbox: $name, $size ($(nproc) vCPUs, $(free -g | awk '/^Mem:/ {print $2}') GiB), $(sed -n 's/^PRETTY_NAME=//p' /etc/os-release), HEAD $commit"

run_all() {
  echo "$machine"
  cd ~/torpor || return $?

  if [ "$aot_only" = 0 ]; then
    if [ -z "$project" ]; then
      echo "=== Build Release (Torpor.slnx) ==="
      dotnet build Torpor.slnx -c Release || return $?
      echo "=== Test Release (Torpor.slnx) ==="
      if [ "${#arguments[@]}" -gt 0 ]; then
        dotnet test --solution Torpor.slnx -c Release --no-build "${arguments[@]}" || return $?
      else
        dotnet test --solution Torpor.slnx -c Release --no-build || return $?
      fi
    else
      echo "=== Test Release ($project) ==="
      if [ "${#arguments[@]}" -gt 0 ]; then
        dotnet test --project "$project" -c Release "${arguments[@]}" || return $?
      else
        dotnet test --project "$project" -c Release || return $?
      fi
    fi
  fi

  if [ "$aot" = 1 ]; then
    echo "=== Native AOT: Npgsql scenarios and Ordering sample ==="
    scripts/test-npgsql-aot.sh || return $?

    echo "=== Native AOT: Torpor.Spikes.AotAccess and Torpor.Samples.Tests ==="
    scripts/test-aot-spikes.sh || return $?
  fi
}

status=0
{
  run_all
} > "$results/test.log" 2>&1 < /dev/null || status=$?

copy_test_results
SCRIPT
# shellcheck disable=SC2016 # $HOME expands inside the sandbox
  sbx_emit_exit_line "status" '$HOME/test.exit'
} > "$SBX_STAGING/run.sh"

sbx_start_detached "$SBX_STAGING/run.sh"

echo "test-cloud: running on $SBX_SANDBOX; polling every ${poll_seconds}s" >&2

# shellcheck disable=SC2016 # expands inside the sandbox
sbx_poll_until_done "$poll_seconds" '$HOME/test.exit' 'tail -n 1 ~/results/test.log 2> /dev/null'

destination="$SBX_ROOT/TestResults/cloud/$run_dir_name"
logs="$destination/test.log"
prepare_cmd="
  if [ ! -d ~/results/TestResults ]; then
    $copy_results_helper
    copy_test_results
  fi
"

sbx_collect_results "$destination" "$prepare_cmd"

status="$SBX_RUN_STATUS"

if [ "$SBX_RUN_ENDED" = 1 ] && [ "$status" != 0 ]; then
  echo "test-cloud: the run failed inside the sandbox (exited $status); see $logs." >&2
  status=5
fi

echo "test-cloud: sandbox $SBX_NAME exit $status; results in $destination" >&2
exit "$status"
