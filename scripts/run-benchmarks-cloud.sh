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
#                                       sandbox is deleted, never left billing.
#
# Requires a signed-in sbx (run "sbx login" once in a terminal). The sandbox is created from the
# "shell" kit on linux/amd64, receives the committed HEAD (git archive, so uncommitted changes are
# not benchmarked), installs the SDK of global.json plus the .NET 10 runtime, and runs the suite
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

if ! git -C "$root" diff --quiet HEAD; then
  echo "run-benchmarks-cloud: uncommitted changes are not benchmarked; the sandbox gets HEAD." >&2
fi

sdk_version="$(sed -n 's/.*"version": *"\([^"]*\)".*/\1/p' "$root/global.json" | head -n 1)"
name="torpor-bench-$(date -u +%Y%m%d-%H%M%S)"
staging="$(mktemp -d)"

cleanup() {
  if [ -n "$sandbox" ]; then
    sbx --cloud rm --force "$sandbox" > /dev/null 2>&1 \
      || echo "run-benchmarks-cloud: could not remove $sandbox; run: sbx --cloud rm --force $sandbox" >&2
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

sandbox="$(
  sbx --cloud create shell --name "$name" "${shape[@]}" --platform linux/amd64 \
    --ttl "$ttl" --on-timeout delete --no-progress "${network[@]}" \
    | grep -o 'sbx_[a-z0-9]*' | head -n 1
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
  sudo DEBIAN_FRONTEND=noninteractive apt-get install -y -qq curl ca-certificates libicu76 > /dev/null
  curl -fsSL https://builds.dotnet.microsoft.com/dotnet/scripts/v1/dotnet-install.sh -o /tmp/dotnet-install.sh
  bash /tmp/dotnet-install.sh --version $sdk_version --install-dir ~/.dotnet > /dev/null
  bash /tmp/dotnet-install.sh --channel 10.0 --runtime dotnet --install-dir ~/.dotnet > /dev/null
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
"

echo "run-benchmarks-cloud: running on $sandbox; polling every ${poll_seconds}s" >&2

while ! remote 'test -f ~/bench.exit' > /dev/null 2>&1; do
  sleep "$poll_seconds"
  remote 'tail -n 1 ~/bench.log 2> /dev/null' 2> /dev/null | cut -c1-160 >&2 || true
done

status="$(remote 'cat ~/bench.exit')"
destination="$root/BenchmarkDotNet.Artifacts/cloud/$name"

remote "
  mkdir -p ~/results
  cp ~/bench.log ~/results/
  if [ -d ~/torpor/BenchmarkDotNet.Artifacts ]; then cp -r ~/torpor/BenchmarkDotNet.Artifacts ~/results/; fi
  tar czf ~/results.tar.gz -C ~/results .
"
sbx --cloud cp "$sandbox:/home/agent/results.tar.gz" "$staging/results.tar.gz" > /dev/null
mkdir -p "$destination"
tar xzf "$staging/results.tar.gz" -C "$destination"

echo "run-benchmarks-cloud: exit $status; results in $destination" >&2
exit "$status"
