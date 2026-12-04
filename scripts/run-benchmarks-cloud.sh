#!/usr/bin/env bash
# Runs scripts/run-benchmarks.sh, unchanged, on a throwaway Docker cloud sandbox (sbx), so a published
# run does not depend on how busy the developer's machine is. Arguments after -- go to
# BenchmarkDotNet, for example:
#   scripts/run-benchmarks-cloud.sh -- --filter '*' --launchCount 3            # the published run
#   scripts/run-benchmarks-cloud.sh --size large -- --filter '*GetById*' --job short
#
# Options:
#   --size micro|small|medium|large|xl  sandbox shape (default medium: 4 vCPU / 8 GiB). The PostgreSQL
#                                       container keeps run-benchmarks.sh's limits (2 CPUs, 2 GiB), so
#                                       medium leaves 2 vCPUs to the benchmark process, as locally.
#   --ttl DURATION                      hard deadline of the sandbox (default 4h); on timeout the
#                                       sandbox is deleted, never left billing. It also ends a run
#                                       that takes longer, so give long runs a longer TTL.
#
# JIT only: Native AOT runs (--runtimes nativeaot*) are rejected, since the sandbox does not install
# the AOT toolchain.
#
# Requires a signed-in sbx (run "sbx login" once in a terminal). The sandbox runs the image of the
# "shell" kit, pinned by digest, on linux/amd64, receives the committed HEAD (git archive, so
# uncommitted changes are not benchmarked), installs the SDK of global.json plus the runtime of the
# benchmark project, and runs the suite
# with PostgreSQL in Docker inside the sandbox. Results land in
# BenchmarkDotNet.Artifacts/cloud/<sandbox name>/ (git-ignored). The sandbox is removed on exit,
# also on failure or Ctrl+C.
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
size="medium"
ttl="4h"
sandbox=""
poll_seconds=30

usage() {
  sed -n '2,20p' "$0" | sed 's/^# \{0,1\}//' >&2
  exit 2
}

while [ $# -gt 0 ]; do
  case "$1" in
    --size)
      size="${2:?--size needs a value}"
      shift 2
      ;;
    --ttl)
      ttl="${2:?--ttl needs a value}"
      shift 2
      ;;
    --)
      shift
      break
      ;;
    *)
      usage
      ;;
  esac
done

case "$size" in
  micro) shape=(--cpus 1 --memory 2g) ;;
  small) shape=(--cpus 2 --memory 4g) ;;
  medium) shape=(--cpus 4 --memory 8g) ;;
  large) shape=(--cpus 8 --memory 16g) ;;
  xl) shape=(--cpus 16 --memory 32g) ;;
  *) usage ;;
esac

if [ $# -eq 0 ]; then
  echo "run-benchmarks-cloud: pass the BenchmarkDotNet arguments after --." >&2
  exit 2
fi

for argument in "$@"; do
  if [[ "$argument" == *nativeaot* ]]; then
    echo "run-benchmarks-cloud: Native AOT runs are not supported in the sandbox (JIT only)." >&2
    exit 2
  fi
done

ttl_seconds() {
  local value seconds
  value="$(printf '%s' "$1" | tr '[:upper:]' '[:lower:]')" # bash 3.2 (macOS) has no ${1,,}

  if [[ ! "$value" =~ ^(([0-9]+)h)?(([0-9]+)m)?(([0-9]+)s)?$ ]] || [ -z "$value" ]; then
    echo "run-benchmarks-cloud: --ttl takes a duration such as 4h, 90m or 1h30m." >&2
    exit 2
  fi

  seconds=$((${BASH_REMATCH[2]:-0} * 3600 + ${BASH_REMATCH[4]:-0} * 60 + ${BASH_REMATCH[6]:-0}))
  echo "$seconds"
}

ttl_total="$(ttl_seconds "$ttl")" || exit 2
deadline=$(($(date +%s) + ttl_total))

if [ -n "$(git -C "$root" status --porcelain)" ]; then
  echo "run-benchmarks-cloud: uncommitted changes are not benchmarked; the sandbox gets HEAD." >&2
fi

sdk_version="$(sed -n 's/.*"version": *"\([^"]*\)".*/\1/p' "$root/global.json" | head -n 1)"
runtime_channel="$(
  sed -n 's/.*<TargetFramework>net\([0-9.]*\)<.*/\1/p' \
    "$root/benchmarks/Torpor.Benchmarks/Torpor.Benchmarks.csproj" | head -n 1
)"
name="torpor-bench-$(date -u +%Y%m%d-%H%M%S)"
staging="$(mktemp -d)"

# The image of sbx's "shell" kit, pinned by digest: the run does not change when the kit does, and
# it does not depend on the CLI accepting the kit's descriptor (sbx 0.55 rejected a later one).
image="docker.io/sbx/shell@sha256:7eec7a4de30a52cb51661b30d29392fa793bd56c048d0db28144219972d1f4bb"
creating=0

cleanup() {
  # By name when create was interrupted before it reported the ID.
  local target="${sandbox:-}"

  if [ -z "$target" ] && [ "$creating" = 1 ]; then
    target="$name"
  fi

  if [ -n "$target" ]; then
    sbx --cloud rm --force "$target" > /dev/null 2>&1 \
      || echo "run-benchmarks-cloud: could not remove $target; run: sbx --cloud rm --force $target" >&2
  fi

  rm -rf "$staging"
}

trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

remote() {
  sbx --cloud exec "$sandbox" bash -c "$1"
}

# Egress the sandbox needs: Debian packages, the .NET install script and builds, NuGet, Docker Hub.
allowed=(
  deb.debian.org security.debian.org
  builds.dotnet.microsoft.com dotnetcli.azureedge.net '*.microsoft.com'
  api.nuget.org '*.nuget.org'
  # Image blobs come from the CDN host; a wildcard matches one label only, so it is named in full.
  registry-1.docker.io auth.docker.io '*.docker.io' production.cloudfront.docker.com
)
network=()

for host in "${allowed[@]}"; do
  network+=(--allow-network "$host")
done

echo "run-benchmarks-cloud: creating $name ($size, linux/amd64, ttl $ttl)" >&2

creating=1
sandbox="$(
  sbx --cloud create --name "$name" --image-ref "$image" "${shape[@]}" --platform linux/amd64 \
    --ttl "$ttl" --on-timeout delete --no-progress "${network[@]}" \
    | grep -o 'sbx_[a-z0-9]*' | head -n 1 || true
)"

if [ -z "$sandbox" ]; then
  echo "run-benchmarks-cloud: sbx did not report a sandbox ID." >&2
  exit 1
fi

git -C "$root" archive --format=tar.gz -o "$staging/source.tar.gz" HEAD
sbx --cloud cp "$staging/source.tar.gz" "$sandbox:/home/agent/source.tar.gz" > /dev/null

# The image (Docker Hardened Images, Debian) lacks hostname and logger, which some dpkg
# post-install scripts call; install them before anything else.
remote "
  set -e
  mkdir -p ~/torpor && tar xzf ~/source.tar.gz -C ~/torpor
  sudo apt-get update -qq > /dev/null 2>&1 || true
  sudo DEBIAN_FRONTEND=noninteractive apt-get install -y -qq hostname bsdutils > /dev/null
  # ICU for .NET: the runtime package of whatever Debian release the image is on (libicuNN).
  icu=\$(apt-cache search --names-only '^libicu[0-9]+\$' | cut -d ' ' -f 1 | sort -V | tail -n 1)
  sudo DEBIAN_FRONTEND=noninteractive apt-get install -y -qq curl ca-certificates \"\$icu\" > /dev/null
  curl -fsSL https://builds.dotnet.microsoft.com/dotnet/scripts/v1/dotnet-install.sh -o /tmp/dotnet-install.sh
  bash /tmp/dotnet-install.sh --version $sdk_version --install-dir ~/.dotnet > /dev/null
  bash /tmp/dotnet-install.sh --channel $runtime_channel --runtime dotnet --install-dir ~/.dotnet > /dev/null
  docker info > /dev/null
"

arguments="$(printf '%q ' "$@")"

# Detached inside the sandbox: an exec session may drop during a run of an hour or more.
remote "
  cat > ~/run.sh << 'SCRIPT'
#!/bin/bash
cd ~/torpor
export PATH=\$HOME/.dotnet:\$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 HUSKY=0
{
  echo \"// Sandbox: $name, $size (\$(nproc) vCPUs, \$(free -g | awk '/^Mem:/ {print \$2}') GiB), \$(lscpu | sed -n 's/^Model name: *//p'), \$(sed -n 's/^PRETTY_NAME=//p' /etc/os-release)\"
  scripts/run-benchmarks.sh $arguments
} > ~/bench.log 2>&1 < /dev/null
echo \$? > ~/bench.exit
SCRIPT
  chmod +x ~/run.sh
  nohup ~/run.sh > /dev/null 2>&1 &
  echo \$! > ~/run.pid
"

echo "run-benchmarks-cloud: running on $sandbox; polling every ${poll_seconds}s" >&2

# done: the run wrote its exit status; running: still going; stopped: the run died without one
# (killed, out of memory). Several failed polls in a row mean the sandbox is gone or unreachable.
failed_polls=0
status=""

while [ -z "$status" ]; do
  sleep "$poll_seconds"

  state="$(
    remote 'if [ -f ~/bench.exit ]; then echo done; elif kill -0 "$(cat ~/run.pid)" 2> /dev/null;
      then echo running; else echo stopped; fi' 2> /dev/null || echo unreachable
  )"

  case "$state" in
    *done*)
      status="$(remote 'cat ~/bench.exit' | tr -dc '0-9')"
      status="${status:-1}"
      ;;
    *running*)
      failed_polls=0
      remote 'tail -n 1 ~/bench.log 2> /dev/null' 2> /dev/null | cut -c1-160 >&2 || true
      ;;
    *stopped*)
      echo "run-benchmarks-cloud: the run stopped without an exit status; fetching its log." >&2
      status=1
      ;;
    *)
      failed_polls=$((failed_polls + 1))

      if [ "$failed_polls" -ge 5 ]; then
        echo "run-benchmarks-cloud: lost contact with $sandbox (deleted by its TTL?)." >&2
        exit 1
      fi
      ;;
  esac

  if [ -z "$status" ] && [ "$(date +%s)" -ge "$deadline" ]; then
    echo "run-benchmarks-cloud: the --ttl of $ttl elapsed; the sandbox is deleted. Use a longer --ttl." >&2
    exit 1
  fi
done
destination="$root/BenchmarkDotNet.Artifacts/cloud/$name"

remote "
  mkdir -p ~/results
  cp ~/bench.log ~/results/ 2> /dev/null || true
  if [ -d ~/torpor/BenchmarkDotNet.Artifacts ]; then cp -r ~/torpor/BenchmarkDotNet.Artifacts ~/results/; fi
  tar czf ~/results.tar.gz -C ~/results .
"
sbx --cloud cp "$sandbox:/home/agent/results.tar.gz" "$staging/results.tar.gz" > /dev/null
mkdir -p "$destination"
tar xzf "$staging/results.tar.gz" -C "$destination"

echo "run-benchmarks-cloud: exit $status; results in $destination" >&2
exit "$status"
