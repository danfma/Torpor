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
#   --aot-only                          run only scripts/test-npgsql-aot.sh and the Native AOT spikes.
#   --project PATH                      run `dotnet test --project PATH -c Release` instead of
#                                       building and testing `Torpor.slnx`. Arguments after -- are
#                                       forwarded to `dotnet test`.
#   -h, --help                          print this help and exit.
#
# Pinned dependencies:
#   - sbx "shell" kit image by OCI digest;
#   - dotnet-install.sh by SHA-256 checksum checked before execution;
#   - .NET SDK version from HEAD's global.json;
#   - postgres:18-alpine by multi-arch OCI digest in scripts/test-npgsql-aot.sh,
#     PostgresContainer.Image, ReferenceDatabase.Image, and .github/workflows/ci.yml.
# Floating on purpose:
#   - Debian/dhi.io apt packages (hostname, bsdutils, curl, ca-certificates, libicu*, and for AOT
#     clang and zlib1g-dev) so container CA/distro updates apply across image rebuilds;
#   - secondary .NET runtime via --channel (latest servicing patch of Torpor.Samples.Tests's TFM);
#   - NuGet restore versions resolved from Directory.Packages.props (no packages.lock.json).
#
# Requires a signed-in sbx ("sbx login"). The sandbox runs the "shell" kit image pinned by digest on
# linux/amd64, receives committed HEAD via `git archive`, installs the SDK pinned in HEAD's
# global.json plus the secondary runtime channel, runs Docker for PostgreSQL inside the sandbox,
# copies logs and TestResults back into TestResults/cloud/<sandbox name>/ (git-ignored), and
# removes the sandbox on exit, failure, Ctrl+C or hang-up.
#
# Exit status: 0 all selected suites passed, 1 local or sandbox failure, 2 bad argument,
# 4 sandbox not removed (overrides any other status), 5 suite failed inside the sandbox,
# 129/130/143 hang-up, Ctrl+C or TERM.
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
repo=""
size="large"
ttl="1h"
aot=1
aot_only=0
project=""
extra_args=()
sandbox=""
creating=0
poll_seconds=15
staging=""

# Same pinned digest of sbx's "shell" kit as scripts/run-benchmarks-cloud.sh.
image="docker.io/sbx/shell@sha256:7eec7a4de30a52cb51661b30d29392fa793bd56c048d0db28144219972d1f4bb"
dotnet_install_sha256="082f7685e156738a1b2e2ed8381a621870d4ce8e8c59278034556f05c186eb2e"

fail() {
  echo "test-cloud: $1" >&2
  exit "${2:-1}"
}

usage() {
  sed -n '2,/^set -euo/p' "$0" | grep '^#' | sed 's/^# \{0,1\}//' >&2
  exit "${1:-2}"
}

lowercase() {
  printf '%s' "$1" | tr '[:upper:]' '[:lower:]' # bash 3.2 (macOS) has no ${1,,}
}

ttl_seconds() {
  local value seconds
  value="$(lowercase "$1")"

  if [ -z "$value" ] || [[ ! "$value" =~ ^(([0-9]+)h)?(([0-9]+)m)?(([0-9]+)s)?$ ]]; then
    fail "--ttl takes a duration such as 1h, 45m or 1h30m." 2
  fi

  seconds=$((10#${BASH_REMATCH[2]:-0} * 3600 + 10#${BASH_REMATCH[4]:-0} * 60 + 10#${BASH_REMATCH[6]:-0}))

  if [ "$seconds" -le 0 ]; then
    fail "--ttl must be longer than zero." 2
  fi

  echo "$seconds"
}

checked_version() {
  if [[ ! "$3" =~ ^[0-9][0-9A-Za-z.-]*$ ]]; then
    fail "could not read $1 from $2 (got '$3')."
  fi

  echo "$3"
}

sdk_version_of() {
  local content matches
  content="$(git -C "$root" show "$1:global.json")" || fail "could not read global.json from $1."
  matches="$(sed -n 's/.*"version": *"\([^"]*\)".*/\1/p' <<< "$content")"
  checked_version "the SDK version of global.json" "$1" "${matches%%$'\n'*}"
}

runtime_channel_of() {
  local content matches
  content="$(git -C "$root" show "$1:tests/Torpor.Samples.Tests/Torpor.Samples.Tests.csproj")" \
    || fail "could not read Torpor.Samples.Tests.csproj from $1."
  matches="$(sed -n 's/.*<TargetFramework>net\([0-9.]*\)<.*/\1/p' <<< "$content")"
  checked_version "the TargetFramework of Torpor.Samples.Tests" "$1" "${matches%%$'\n'*}"
}

while [ $# -gt 0 ]; do
  case "$1" in
    --size | --ttl | --repo | --project)
      [ $# -ge 2 ] || usage 2

      case "$1" in
        --size) size="$2" ;;
        --ttl) ttl="$2" ;;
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
  root="$(cd "$repo" && pwd)"
fi

git -C "$root" rev-parse --is-inside-work-tree > /dev/null 2>&1 \
  || fail "--repo: '$root' is not inside a git worktree." 2

case "$size" in
  micro) shape=(--cpus 1 --memory 2g) ;;
  small) shape=(--cpus 2 --memory 4g) ;;
  medium) shape=(--cpus 4 --memory 8g) ;;
  large) shape=(--cpus 8 --memory 16g) ;;
  xl) shape=(--cpus 16 --memory 32g) ;;
  *) usage 2 ;;
esac

if [ "$aot_only" = 1 ]; then
  [ "$aot" = 1 ] || fail "--no-aot and --aot-only cannot be combined." 2
  [ -z "$project" ] || fail "--project and --aot-only cannot be combined." 2
  [ "${#extra_args[@]}" -eq 0 ] || fail "extra dotnet test arguments cannot be combined with --aot-only." 2
fi

if [ -n "$project" ]; then
  [[ "$project" != -* ]] || fail "--project takes a relative path inside the repository." 2
  [ -e "$root/$project" ] || fail "--project: '$project' does not exist in $root." 2
fi

ttl_total="$(ttl_seconds "$ttl")" || exit 2

if [ -n "$(git -C "$root" status --porcelain)" ]; then
  echo "test-cloud: uncommitted changes are not tested; the sandbox gets HEAD." >&2
fi

head_commit="$(git -C "$root" rev-parse --verify HEAD)" || fail "could not resolve HEAD."
sdk_version="$(sdk_version_of "$head_commit")"
runtime_channel="$(runtime_channel_of "$head_commit")"

name="torpor-test-$(date -u +%Y%m%d-%H%M%S)-$$-$RANDOM"
staging="$(mktemp -d)"

pause() {
  sleep "$1" &
  wait $!
}

patiently() {
  local attempt

  for attempt in 1 2 3; do
    if "$@"; then
      return 0
    fi

    [ "$attempt" -eq 3 ] || pause 10
  done

  return 1
}

# shellcheck disable=SC2329 # called through patiently
remove_sandbox() {
  sbx --cloud rm --force "$1" > /dev/null 2>&1
}

# shellcheck disable=SC2329 # called through patiently
sandbox_absent() {
  local listing json_array='^[[:space:]]*\['

  listing="$(sbx --cloud ls --format json 2> /dev/null)" || return 1
  [[ "$listing" =~ $json_array ]] || return 1

  if grep -qF "\"$name\"" <<< "$listing"; then
    return 1
  fi

  ! { [ -n "$sandbox" ] && grep -qF "\"$sandbox\"" <<< "$listing"; }
}

# shellcheck disable=SC2329 # the EXIT trap
cleanup() {
  local status=$? target="$sandbox"

  trap '' INT TERM HUP

  if [ -z "$target" ] && [ "$creating" = 1 ]; then
    target="$name"
  fi

  if [ -n "$target" ]; then
    patiently remove_sandbox "$target" || true

    if [ "$target" != "$name" ] && ! sandbox_absent; then
      patiently remove_sandbox "$name" || true
    fi

    if ! patiently sandbox_absent; then
      echo "test-cloud: could not confirm the removal of the sandbox $name (${sandbox:-no ID reported}); its --ttl of $ttl deletes it at the latest. Remove it now: sbx --cloud rm --force ${sandbox:-$name}" >&2
      status=4
    fi
  fi

  [ -z "$staging" ] || rm -rf "$staging"

  exit "$status"
}

trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM
trap 'exit 129' HUP

remote() {
  sbx --cloud exec "$sandbox" bash -c "$1" < /dev/null
}

allowed=(
  deb.debian.org security.debian.org
  builds.dotnet.microsoft.com
  api.nuget.org '*.nuget.org'
  registry-1.docker.io auth.docker.io '*.docker.io' production.cloudfront.docker.com
)

if [ "$aot" = 1 ]; then
  allowed+=(dhi.io)
fi

network=()

for host in "${allowed[@]}"; do
  network+=(--allow-network "$host")
done

echo "test-cloud: creating $name ($size, linux/amd64, ttl $ttl) for HEAD ${head_commit:0:12}" >&2

creating=1
created="$(
  sbx --cloud create --name "$name" --image-ref "$image" "${shape[@]}" --platform linux/amd64 \
    --ttl "$ttl" --on-timeout delete --no-progress --no-input "${network[@]}" < /dev/null
)" || fail "sbx could not create the sandbox."
sandbox_matches="$(grep -oE 'sbx_[a-z0-9]+' <<< "$created" || true)"
sandbox="${sandbox_matches%%$'\n'*}"
[ -n "$sandbox" ] || fail "sbx did not report a sandbox ID."

deadline=$(($(date +%s) + ttl_total))

git -C "$root" archive --format=tar.gz -o "$staging/torpor.tar.gz" "$head_commit" \
  || fail "could not archive $head_commit."
sbx --cloud cp "$staging/torpor.tar.gz" "$sandbox:/home/agent/torpor.tar.gz" > /dev/null \
  || fail "could not upload the source to $sandbox."

remote "
  set -e
  exec 3>&1
  setup_log=/tmp/torpor-setup.log
  trap 'code=\$?; if [ \$code -ne 0 ] && [ -f \"\$setup_log\" ]; then cat \"\$setup_log\" >&2; fi' EXIT
  {
    mkdir -p ~/torpor ~/results
    tar xzf ~/torpor.tar.gz -C ~/torpor
    rm -f ~/torpor.tar.gz
    sudo apt-get update -qq || true
    sudo DEBIAN_FRONTEND=noninteractive apt-get -o Dpkg::Options::=--force-confdef -o Dpkg::Options::=--force-confold install -y -qq hostname bsdutils
    icu=\$(apt-cache search --names-only '^libicu[0-9]+\$' | cut -d ' ' -f 1 | sort -V | tail -n 1)
    sudo DEBIAN_FRONTEND=noninteractive apt-get -o Dpkg::Options::=--force-confdef -o Dpkg::Options::=--force-confold install -y -qq curl ca-certificates \"\$icu\"
    curl -fsSL https://builds.dotnet.microsoft.com/dotnet/scripts/v1/dotnet-install.sh -o /tmp/dotnet-install.sh
    echo '$dotnet_install_sha256  /tmp/dotnet-install.sh' | sha256sum -c -
    bash /tmp/dotnet-install.sh --version '$sdk_version' --install-dir ~/.dotnet
    bash /tmp/dotnet-install.sh --channel '$runtime_channel' --runtime dotnet --install-dir ~/.dotnet
    rm -f /tmp/dotnet-install.sh
    if [ '$aot' = 1 ]; then
      sudo DEBIAN_FRONTEND=noninteractive apt-get -o Dpkg::Options::=--force-confdef -o Dpkg::Options::=--force-confold install -y -qq --no-install-recommends clang zlib1g-dev
    fi
    docker info
  } > \"\$setup_log\" 2>&1
  rm -f \"\$setup_log\"
" || fail "could not set up $sandbox (packages, .NET or Docker)."

{
  echo '#!/usr/bin/env bash'
  printf 'name=%q size=%q commit=%q aot=%q aot_only=%q project=%q\n' \
    "$name" "$size" "$head_commit" "$aot" "$aot_only" "$project"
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

    echo "=== Native AOT: Torpor.Spikes.AotAccess ==="
    dotnet publish tests/Torpor.Spikes.AotAccess -c Release -f net10.0 \
      --use-current-runtime -o "$HOME/aot/member-access" 2>&1 \
      | tee "$results/aot-member-access.publish.log" || return $?
    if grep -qE "(warning|error) IL[0-9]{4}" "$results/aot-member-access.publish.log"; then
      echo "test-cloud: Torpor.Spikes.AotAccess produced IL diagnostics." >&2
      return 1
    fi
    "$HOME/aot/member-access/Torpor.Spikes.AotAccess" || return $?

    echo "=== Native AOT: Torpor.Samples.Tests ==="
    dotnet publish tests/Torpor.Samples.Tests -c Release \
      --use-current-runtime -o "$HOME/aot/samples" 2>&1 \
      | tee "$results/aot-samples.publish.log" || return $?
    if grep -qE "(warning|error) IL[0-9]{4}" "$results/aot-samples.publish.log"; then
      echo "test-cloud: Torpor.Samples.Tests produced IL diagnostics." >&2
      return 1
    fi
    "$HOME/aot/samples/Torpor.Samples.Tests" || return $?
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
} > "$staging/run.sh"

sbx --cloud cp "$staging/run.sh" "$sandbox:/home/agent/run.sh" > /dev/null \
  || fail "could not upload the run script to $sandbox."
remote "
  chmod +x ~/run.sh
  nohup ~/run.sh > /dev/null 2>&1 < /dev/null &
  pid=\$!
  echo \"\$pid\" > ~/run.pid
  disown \"\$pid\" 2> /dev/null || disown || true
" || fail "could not start the run on $sandbox."

echo "test-cloud: running on $sandbox; polling every ${poll_seconds}s" >&2

failed_polls=0
status=""
run_ended=0

while [ -z "$status" ]; do
  pause "$poll_seconds"

  state="$(
    # shellcheck disable=SC2016 # expands in the sandbox
    remote 'if [ -f ~/test.exit ]; then echo TORPOR_STATE=done;
      elif kill -0 "$(cat ~/run.pid)" 2> /dev/null; then echo TORPOR_STATE=running;
      else echo TORPOR_STATE=stopped; fi' 2> /dev/null | sed -n 's/^TORPOR_STATE=//p' || true
  )"

  case "$state" in
    done)
      status="$(
        patiently remote 'cat ~/test.exit' 2> /dev/null \
          | sed -n 's/^TORPOR_EXIT=\([0-9]\{1,3\}\)$/\1/p'
      )" || true

      if [ -z "$status" ] || [ "$status" -gt 255 ]; then
        echo "test-cloud: could not read the run's exit status; treating it as failed." >&2
        status=1
      else
        run_ended=1
      fi
      ;;
    running)
      failed_polls=0
      # shellcheck disable=SC2016 # expands in the sandbox
      remote 'tail -n 1 ~/results/test.log 2> /dev/null' 2> /dev/null | cut -c1-160 >&2 || true
      ;;
    stopped)
      echo "test-cloud: the run stopped without an exit status (killed?); fetching its log." >&2
      status=5
      ;;
    *)
      failed_polls=$((failed_polls + 1))
      [ "$failed_polls" -lt 5 ] || fail "lost contact with $sandbox (deleted by its TTL?)."
      ;;
  esac

  if [ -z "$status" ] && [ "$(date +%s)" -ge "$deadline" ]; then
    fail "the --ttl of $ttl elapsed before the run ended; rerun with a longer --ttl."
  fi
done

destination="$root/TestResults/cloud/$name"
logs="$destination/test.log"

patiently remote "
  mkdir -p ~/results
  if [ -d ~/torpor/TestResults ] && [ ! -d ~/results/TestResults ]; then
    cp -r ~/torpor/TestResults ~/results/TestResults
  fi
  tar czf ~/results.tar.gz -C ~/results .
" || fail "could not package the results in the sandbox."
patiently sbx --cloud cp "$sandbox:/home/agent/results.tar.gz" "$staging/results.tar.gz" > /dev/null \
  || fail "could not download the results."
if ! { mkdir -p "$destination" && tar xzf "$staging/results.tar.gz" -C "$destination"; }; then
  fail "could not unpack the results into $destination."
fi

if [ "$run_ended" = 1 ] && [ "$status" != 0 ]; then
  echo "test-cloud: the run failed inside the sandbox (exited $status); see $logs." >&2
  status=5
fi

echo "test-cloud: sandbox $name exit $status; results in $destination" >&2
exit "$status"
