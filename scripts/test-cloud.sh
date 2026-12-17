#!/usr/bin/env bash
# Runs the Torpor Release test suites (including Torpor.Allocations.Tests on net10.0 and net11.0,
# PostgreSQL Testcontainers integration suites) and Native AOT suites inside a throwaway Docker
# cloud sandbox (sbx --cloud).
#
# Usage:
#   scripts/test-cloud.sh [options] [-- <dotnet test arguments>]
#
# Options:
#   --size micro|small|medium|large|xl  sandbox shape (default large: 8 vCPU / 16 GiB).
#   --ttl DURATION                      hard deadline of the sandbox (default 1h); deleted on
#                                       timeout as a safety net.
#   --repo PATH                         git worktree whose HEAD to test (default this script's
#                                       repository); results go into <PATH>/TestResults/cloud/.
#   --no-aot                            skip the Native AOT suites (and clang/zlib1g-dev/dhi.io).
#   --aot-only                          run only scripts/test-npgsql-aot.sh and scripts/test-aot-spikes.sh.
#   --project PATH                      run `dotnet test --project PATH -c Release` instead of
#                                       building and testing `Torpor.slnx`. Arguments after -- are
#                                       forwarded to `dotnet test`.
#   -h, --help                          print this help and exit.
#
# Pinned dependencies (pinned for reproducibility; see scripts/lib/sbx-cloud.sh and CONTRIBUTING.md
# for renewal steps):
#   - sbx "shell" kit image by OCI digest (scripts/lib/sbx-cloud.sh);
#   - dotnet-install.sh by SHA-256 checksum verified before execution (scripts/lib/sbx-cloud.sh);
#   - .NET SDK version from HEAD's global.json;
#   - postgres:18-alpine by multi-arch OCI digest in scripts/test-npgsql-aot.sh,
#     PostgresContainer.Image, and ReferenceDatabase.Image (checked by scripts/check-postgres-image.sh).
# Floating on purpose:
#   - Debian/dhi.io apt packages (hostname, bsdutils, curl, ca-certificates, libicu*, and for AOT
#     clang and zlib1g-dev) so container CA/distro updates apply across image rebuilds;
#   - secondary .NET runtime via --channel from HEAD's .github/workflows/ci.yml
#     (SECONDARY_DOTNET_VERSION);
#   - NuGet restore versions resolved from Directory.Packages.props (no packages.lock.json).
#
# Requires a signed-in sbx ("sbx login"). The sandbox runs the pinned "shell" kit image on
# linux/amd64, receives committed HEAD via `git archive`, installs the SDK pinned in HEAD's
# global.json plus the CI secondary runtime channel, runs Docker for PostgreSQL inside the sandbox,
# copies logs and TestResults back into TestResults/cloud/<sandbox name>/ (git-ignored), and
# removes the sandbox on exit, failure, Ctrl+C or hang-up.
#
# Exit status: 0 all selected suites passed, 1 local or sandbox failure, 2 bad argument,
# 4 sandbox not removed (overrides any other status), 5 suite failed inside the sandbox,
# 129/130/143 hang-up, Ctrl+C or TERM.
set -euo pipefail

script_dir="$(cd "$(dirname "$0")" && pwd)"
SBX_SCRIPT_NAME="test-cloud"
SBX_ROOT="$(cd "$script_dir/.." && pwd)"
SBX_TTL="1h"

# shellcheck source=scripts/lib/sbx-cloud.sh
source "$script_dir/lib/sbx-cloud.sh"

repo=""
size="large"
aot=1
aot_only=0
project=""
extra_args=()
poll_seconds=15

while [ $# -gt 0 ]; do
  case "$1" in
    --size | --ttl | --repo | --project)
      [ $# -ge 2 ] || usage 2

      case "$1" in
        --size) size="$2" ;;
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
      usage 0
      ;;
    --)
      shift
      extra_args=("$@")
      break
      ;;
    *)
      usage 2
      ;;
  esac
done

if [ -n "$repo" ]; then
  [[ "$repo" != -* ]] || fail "--repo takes a path to a git worktree." 2
  [ -d "$repo" ] || fail "--repo: '$repo' is not a directory." 2
  SBX_ROOT="$(cd "$repo" && pwd)"
fi

git -C "$SBX_ROOT" rev-parse --is-inside-work-tree > /dev/null 2>&1 \
  || fail "--repo: '$SBX_ROOT' is not inside a git worktree." 2

sbx_size_shape "$size"

if [ "$aot_only" = 1 ]; then
  [ "$aot" = 1 ] || fail "--no-aot and --aot-only cannot be combined." 2
  [ -z "$project" ] || fail "--project and --aot-only cannot be combined." 2
  [ "${#extra_args[@]}" -eq 0 ] || fail "extra dotnet test arguments cannot be combined with --aot-only." 2
fi

if [ -n "$project" ]; then
  [[ "$project" != -* ]] || fail "--project takes a relative path inside the repository." 2
  [ -e "$SBX_ROOT/$project" ] || fail "--project: '$project' does not exist in $SBX_ROOT." 2
fi

SBX_TTL_TOTAL="$(ttl_seconds "$SBX_TTL")" || exit 2

if [ -n "$(git -C "$SBX_ROOT" status --porcelain)" ]; then
  echo "test-cloud: uncommitted changes are not tested; the sandbox gets HEAD." >&2
fi

head_commit="$(git -C "$SBX_ROOT" rev-parse --verify HEAD)" || fail "could not resolve HEAD."
sdk_version="$(sdk_version_of "$head_commit")"
runtime_channel="$(ci_runtime_channel_of "$head_commit")"

SBX_NAME="torpor-test-$(date -u +%Y%m%d-%H%M%S)-$$-$RANDOM"
sbx_install_traps

echo "test-cloud: creating $SBX_NAME ($size, linux/amd64, ttl $SBX_TTL) for HEAD ${head_commit:0:12}" >&2

sbx_create "$aot"
sbx_upload_tree "$head_commit" "torpor"
sbx_setup_sandbox "$sdk_version" "$runtime_channel" "$aot" \
  "mkdir -p ~/torpor && tar xzf ~/torpor.tar.gz -C ~/torpor && rm -f ~/torpor.tar.gz"

{
  echo '#!/usr/bin/env bash'
  printf 'name=%q size=%q commit=%q aot=%q aot_only=%q project=%q\n' \
    "$SBX_NAME" "$size" "$head_commit" "$aot" "$aot_only" "$project"
  printf 'arguments=('
  if [ "${#extra_args[@]}" -gt 0 ]; then
    printf '%q ' "${extra_args[@]}"
  fi
  printf ')\n'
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

if [ -d ~/torpor/TestResults ]; then
  cp -r ~/torpor/TestResults "$results/TestResults"
fi

echo "TORPOR_EXIT=$status" > ~/test.exit.tmp && mv ~/test.exit.tmp ~/test.exit
SCRIPT
} > "$SBX_STAGING/run.sh"

sbx_start_detached "$SBX_STAGING/run.sh"

echo "test-cloud: running on $SBX_SANDBOX; polling every ${poll_seconds}s" >&2

# shellcheck disable=SC2016 # expands inside the sandbox
sbx_poll_until_done "$poll_seconds" '$HOME/test.exit' 'tail -n 1 ~/results/test.log 2> /dev/null'

destination="$SBX_ROOT/TestResults/cloud/$SBX_NAME"
logs="$destination/test.log"
package_cmd="
  mkdir -p ~/results
  if [ -d ~/torpor/TestResults ] && [ ! -d ~/results/TestResults ]; then
    cp -r ~/torpor/TestResults ~/results/TestResults
  fi
  tar czf ~/results.tar.gz -C ~/results .
"

if [ "$SBX_TIMED_OUT" = 1 ]; then
  if sbx_download_results "$destination" "$package_cmd"; then
    fail "the --ttl of $SBX_TTL elapsed before the run ended (logs copied to $destination); rerun with a longer --ttl."
  fi

  fail "the --ttl of $SBX_TTL elapsed before the run ended; rerun with a longer --ttl."
fi

sbx_download_results "$destination" "$package_cmd" || exit 1

status="$SBX_RUN_STATUS"

if [ "$SBX_RUN_ENDED" = 1 ] && [ "$status" != 0 ]; then
  echo "test-cloud: the run failed inside the sandbox (exited $status); see $logs." >&2
  status=5
fi

echo "test-cloud: sandbox $SBX_NAME exit $status; results in $destination" >&2
exit "$status"
