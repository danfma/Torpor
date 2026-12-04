#!/usr/bin/env bash
# Runs scripts/run-benchmarks.sh, unchanged, on a throwaway Docker cloud sandbox (sbx), so a published
# run does not depend on how busy the developer's machine is. Arguments after -- go to
# BenchmarkDotNet, for example:
#   scripts/run-benchmarks-cloud.sh -- --filter '*' --launchCount 3            # the published run
#   scripts/run-benchmarks-cloud.sh --size large -- --filter '*GetById*' --job short
#   scripts/run-benchmarks-cloud.sh -- --filter '*EndToEnd*.Torpor' '*EndToEnd*.DapperAot' \
#     --runtimes nativeaot10.0                                      # end-to-end under Native AOT
#
# Options:
#   --size micro|small|medium|large|xl  sandbox shape (default medium: 4 vCPU / 8 GiB). The PostgreSQL
#                                       container keeps run-benchmarks.sh's limits (2 CPUs, 2 GiB), so
#                                       medium leaves 2 vCPUs to the benchmark process, as locally.
#   --ttl DURATION                      hard deadline of the sandbox (default 4h, 6h for Native AOT);
#                                       on timeout the sandbox is deleted, never left billing. It also
#                                       ends a run that takes longer, so give long runs a longer TTL.
#
# Native AOT: when --runtimes names a nativeaot moniker (--runtimes nativeaot10.0, -r nativeaot10.0,
# -rnativeaot10.0 or --runtimes=nativeaot10.0; jobs declared in code are not detected), the sandbox
# also installs clang and zlib1g-dev, the toolchain the ILCompiler links with; JIT runs skip that
# step. Each AOT benchmark is compiled natively for minutes, so the default --ttl rises to 6h.
# --artifacts (-a) is rejected: results always come back from the default folder.
#
# Requires a signed-in sbx (run "sbx login" once in a terminal). The sandbox runs the image of the
# "shell" kit, pinned by digest, on linux/amd64, receives the committed HEAD (git archive, so
# uncommitted changes are not benchmarked), installs the SDK of HEAD's global.json plus the runtime
# of HEAD's benchmark project, and runs the suite with PostgreSQL in Docker inside the sandbox.
# Results land in BenchmarkDotNet.Artifacts/cloud/<sandbox name>/ (git-ignored). The sandbox is
# removed on exit, on failure, on Ctrl+C and on a closed terminal; only SIGKILL skips that, and then
# the TTL deletes it.
#
# Exit status: 0 measured, 1 local or sandbox failure, 2 bad argument, 3 benchmarks failed or nothing
# ran, 4 sandbox not removed (over any other status), 5 the run failed inside the sandbox, 129/130/143
# hang-up, Ctrl+C or TERM. CONTRIBUTING.md ("Run the benchmarks") lists every case behind each code.
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
size="medium"
ttl="4h"
ttl_given=0
sandbox=""
creating=0
poll_seconds=30
staging=""
aot=0
runtimes=0

# The image of sbx's "shell" kit, pinned by digest: the run does not change when the kit does, and
# it does not depend on the CLI accepting the kit's descriptor (sbx 0.55 rejected a later one).
image="docker.io/sbx/shell@sha256:7eec7a4de30a52cb51661b30d29392fa793bd56c048d0db28144219972d1f4bb"

fail() {
  echo "run-benchmarks-cloud: $1" >&2
  exit "${2:-1}"
}

usage() {
  sed -n '2,/^set -euo/p' "$0" | grep '^#' | sed 's/^# \{0,1\}//' >&2
  exit 2
}

lowercase() {
  printf '%s' "$1" | tr '[:upper:]' '[:lower:]' # bash 3.2 (macOS) has no ${1,,}
}

ttl_seconds() {
  local value seconds
  value="$(lowercase "$1")"

  if [ -z "$value" ] || [[ ! "$value" =~ ^(([0-9]+)h)?(([0-9]+)m)?(([0-9]+)s)?$ ]]; then
    fail "--ttl takes a duration such as 4h, 90m or 1h30m." 2
  fi

  # 10#: a leading zero (08m) is decimal, not octal.
  seconds=$((10#${BASH_REMATCH[2]:-0} * 3600 + 10#${BASH_REMATCH[4]:-0} * 60 + 10#${BASH_REMATCH[6]:-0}))

  if [ "$seconds" -le 0 ]; then
    fail "--ttl must be longer than zero." 2
  fi

  echo "$seconds"
}

# A value read from HEAD that is interpolated into the sandbox's shell: digits, letters, dots and
# dashes only.
checked_version() {
  if [[ ! "$2" =~ ^[0-9][0-9A-Za-z.-]*$ ]]; then
    fail "could not read $1 from HEAD (got '$2')."
  fi

  echo "$2"
}

while [ $# -gt 0 ]; do
  case "$1" in
    --size | --ttl)
      [ $# -ge 2 ] || usage

      if [ "$1" = "--size" ]; then
        size="$2"
      else
        ttl="$2"
        ttl_given=1
      fi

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

[ $# -gt 0 ] || fail "pass the BenchmarkDotNet arguments after --." 2

# Native AOT only from the values of --runtimes (-r): a filter naming a NativeAot benchmark is not one.
# Long options take --name=VALUE, short ones -xVALUE (CommandLineParser 2.9.1, case-insensitive here).
for argument in "$@"; do
  value="$(lowercase "$argument")"

  case "$value" in
    --artifacts* | -a*) fail "--artifacts (-a) is not supported: results come back from the default folder." 2 ;;
    --runtimes | -r)
      runtimes=1
      continue
      ;;
    --runtimes=*)
      runtimes=1
      value="${value#--runtimes=}"
      ;;
    -r*)
      # CommandLineParser 2.9.1 reads -rVALUE as -r VALUE (and -r=VALUE as the value =VALUE).
      runtimes=1
      value="${value#-r}"
      ;;
    -*)
      runtimes=0
      continue
      ;;
  esac

  if [ "$runtimes" = 1 ] && [[ "$value" == nativeaot* ]]; then
    aot=1
  fi
done

if [ "$ttl_given" = 0 ] && [ "$aot" = 1 ]; then
  ttl="6h"
fi

ttl_total="$(ttl_seconds "$ttl")" || exit 2

if [ -n "$(git -C "$root" status --porcelain)" ]; then
  echo "run-benchmarks-cloud: uncommitted changes are not benchmarked; the sandbox gets HEAD." >&2
fi

# From HEAD, like the source the sandbox receives, not from the working tree.
sdk_version="$(checked_version "the SDK version of global.json" "$(
  git -C "$root" show HEAD:global.json | sed -n 's/.*"version": *"\([^"]*\)".*/\1/p' | head -n 1
)")"
runtime_channel="$(checked_version "the TargetFramework of Torpor.Benchmarks" "$(
  git -C "$root" show HEAD:benchmarks/Torpor.Benchmarks/Torpor.Benchmarks.csproj \
    | sed -n 's/.*<TargetFramework>net\([0-9.]*\)<.*/\1/p' | head -n 1
)")"

# Unique per invocation: cleanup may remove by name, so two runs must never share one.
name="torpor-bench-$(date -u +%Y%m%d-%H%M%S)-$$-$RANDOM"
staging="$(mktemp -d)"

# Interruptible: a signal ends the wait at once instead of after the sleep.
pause() {
  sleep "$1" &
  wait $!
}

# Retries a step whose loss would throw away a finished run (results, exit status) or leak the
# sandbox.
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

remove_sandbox() {
  sbx --cloud rm --force "$1" > /dev/null 2>&1
}

# Removal is confirmed only by a listing that succeeds and shows neither the name nor the ID: sbx 0.55
# reports success when removing an unknown ID, so a successful rm proves nothing.
sandbox_absent() {
  local listing json_array='^[[:space:]]*\['

  listing="$(sbx --cloud ls --format json 2> /dev/null)" || return 1
  [[ "$listing" =~ $json_array ]] || return 1

  if grep -qF "\"$name\"" <<< "$listing"; then
    return 1
  fi

  ! { [ -n "$sandbox" ] && grep -qF "\"$sandbox\"" <<< "$listing"; }
}

cleanup() {
  local status=$? target="$sandbox"

  # A second Ctrl+C must not interrupt the removal.
  trap '' INT TERM HUP

  # By name when create was interrupted before it reported the ID.
  if [ -z "$target" ] && [ "$creating" = 1 ]; then
    target="$name"
  fi

  # A sandbox left behind bills until its TTL: exit 4 over any other status, so it is never missed.
  # Removal by name fails when create never registered it; the listing then decides.
  if [ -n "$target" ]; then
    patiently remove_sandbox "$target" || true

    if [ "$target" != "$name" ] && ! sandbox_absent; then
      patiently remove_sandbox "$name" || true
    fi

    if ! patiently sandbox_absent; then
      echo "run-benchmarks-cloud: could not confirm the removal of the sandbox $name (${sandbox:-no ID reported}); its --ttl of $ttl deletes it at the latest. Remove it now: sbx --cloud rm --force ${sandbox:-$name}" >&2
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
  sbx --cloud exec "$sandbox" bash -c "$1"
}

# Egress the sandbox needs: Debian packages, the .NET install script and builds, NuGet, Docker Hub.
# dotnet-install.sh downloads GA builds from builds.dotnet.microsoft.com only (its aka.ms lookup falls
# back to it); the retired dotnetcli.azureedge.net CDN is no longer among its feeds.
allowed=(
  deb.debian.org security.debian.org
  builds.dotnet.microsoft.com
  api.nuget.org '*.nuget.org'
  # Image blobs come from the CDN host; a wildcard matches one label only, so it is named in full.
  registry-1.docker.io auth.docker.io '*.docker.io' production.cloudfront.docker.com
)

# The image's base libraries (libc6, zlib1g, gcc-14-base, libcrypt1...) are Docker Hardened Images
# rebuilds (versions ending in +dhiN), and Debian's -dev packages depend on the exact Debian builds,
# so clang cannot come from deb.debian.org. dhi.io, the image's own apt source (signed with a keyring
# the image ships), has the matching -dev builds. Only AOT runs reach it, so JIT runs keep their
# setup. On AOT runs the shared apt-get update also sees dhi.io, so ICU and curl may come as its
# +dhiN builds of the same Debian versions.
if [ "$aot" = 1 ]; then
  allowed+=(dhi.io)
fi

network=()

for host in "${allowed[@]}"; do
  network+=(--allow-network "$host")
done

echo "run-benchmarks-cloud: creating $name ($size, linux/amd64, ttl $ttl)" >&2

creating=1
created="$(
  sbx --cloud create --name "$name" --image-ref "$image" "${shape[@]}" --platform linux/amd64 \
    --ttl "$ttl" --on-timeout delete --no-progress "${network[@]}"
)" || fail "sbx could not create the sandbox."
sandbox="$(printf '%s\n' "$created" | grep -oE 'sbx_[a-z0-9]+' | head -n 1 || true)"
[ -n "$sandbox" ] || fail "sbx did not report a sandbox ID."

# The sandbox's TTL started at create; stop polling at the same moment.
deadline=$(($(date +%s) + ttl_total))

git -C "$root" archive --format=tar.gz -o "$staging/source.tar.gz" HEAD \
  || fail "could not archive HEAD."
sbx --cloud cp "$staging/source.tar.gz" "$sandbox:/home/agent/source.tar.gz" > /dev/null \
  || fail "could not upload the source to $sandbox."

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
  bash /tmp/dotnet-install.sh --version '$sdk_version' --install-dir ~/.dotnet > /dev/null
  bash /tmp/dotnet-install.sh --channel '$runtime_channel' --runtime dotnet --install-dir ~/.dotnet > /dev/null
  if [ '$aot' = 1 ]; then
    sudo DEBIAN_FRONTEND=noninteractive apt-get install -y -qq --no-install-recommends clang zlib1g-dev > /dev/null
    # BenchmarkDotNet 0.15.8 writes the dnceng feed (pkgs.dev.azure.com) into the NuGet.Config of its
    # generated NativeAOT project, as source nativeAotNuGetFeed; an unreachable source fails that
    # restore. The ILCompiler of a GA SDK comes from nuget.org, so the user configuration disables
    # the feed instead of opening the host. Coupled to BenchmarkDotNet: a new key name re-enables
    # the feed, and a generated config with <clear/> (written when its toolchain sets
    # useNuGetClearTag, which the command line does not) would also drop the nuget.org source here.
    mkdir -p ~/.nuget/NuGet
    cat > ~/.nuget/NuGet/NuGet.Config << 'NUGET'
<?xml version='1.0' encoding='utf-8'?>
<configuration>
  <packageSources>
    <add key='nuget.org' value='https://api.nuget.org/v3/index.json' protocolVersion='3' />
  </packageSources>
  <disabledPackageSources>
    <add key='nativeAotNuGetFeed' value='true' />
  </disabledPackageSources>
</configuration>
NUGET
  fi
  docker info > /dev/null
" || fail "could not set up $sandbox (packages, .NET or Docker)."

arguments="$(printf '%q ' "$@")"

# Detached inside the sandbox: an exec session may drop during a run of an hour or more. The exit
# status is written atomically (temp file, then rename), as a sentinel line.
remote "
  cat > ~/run.sh << 'SCRIPT'
#!/bin/bash
cd ~/torpor
export PATH=\$HOME/.dotnet:\$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 HUSKY=0
{
  echo \"// Sandbox: $name, $size (\$(nproc) vCPUs, \$(free -g | awk '/^Mem:/ {print \$2}') GiB), \$(lscpu | sed -n 's/^Model name: *//p'), \$(sed -n 's/^PRETTY_NAME=//p' /etc/os-release)\"
  scripts/run-benchmarks.sh $arguments
} > ~/bench.log 2>&1 < /dev/null
echo \"TORPOR_EXIT=\$?\" > ~/bench.exit.tmp && mv ~/bench.exit.tmp ~/bench.exit
SCRIPT
  chmod +x ~/run.sh
  nohup ~/run.sh > /dev/null 2>&1 &
  echo \$! > ~/run.pid
" || fail "could not start the run on $sandbox."

echo "run-benchmarks-cloud: running on $sandbox; polling every ${poll_seconds}s" >&2

# Each poll prints one sentinel line: TORPOR_STATE=done (the exit status is written), running, or
# stopped (the run died without one: killed, out of memory). Five failed polls in a row mean the
# sandbox is gone or unreachable.
failed_polls=0
status=""
run_ended=0

while [ -z "$status" ]; do
  pause "$poll_seconds"

  state="$(
    remote 'if [ -f ~/bench.exit ]; then echo TORPOR_STATE=done;
      elif kill -0 "$(cat ~/run.pid)" 2> /dev/null; then echo TORPOR_STATE=running;
      else echo TORPOR_STATE=stopped; fi' 2> /dev/null | sed -n 's/^TORPOR_STATE=//p' || true
  )"

  case "$state" in
    done)
      status="$(
        patiently remote 'cat ~/bench.exit' 2> /dev/null \
          | sed -n 's/^TORPOR_EXIT=\([0-9]\{1,3\}\)$/\1/p'
      )" || true

      if [ -z "$status" ] || [ "$status" -gt 255 ]; then
        echo "run-benchmarks-cloud: could not read the run's exit status; treating it as failed." >&2
        status=1
      else
        run_ended=1
      fi
      ;;
    running)
      failed_polls=0
      remote 'tail -n 1 ~/bench.log 2> /dev/null' 2> /dev/null | cut -c1-160 >&2 || true
      ;;
    stopped)
      echo "run-benchmarks-cloud: the run stopped without an exit status (killed?); fetching its log." >&2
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

destination="$root/BenchmarkDotNet.Artifacts/cloud/$name"

patiently remote "
  mkdir -p ~/results
  cp ~/bench.log ~/results/ 2> /dev/null || true
  if [ -d ~/torpor/BenchmarkDotNet.Artifacts ]; then cp -r ~/torpor/BenchmarkDotNet.Artifacts ~/results/; fi
  tar czf ~/results.tar.gz -C ~/results .
" || fail "could not package the results in the sandbox."
patiently sbx --cloud cp "$sandbox:/home/agent/results.tar.gz" "$staging/results.tar.gz" > /dev/null \
  || fail "could not download the results."
mkdir -p "$destination" && tar xzf "$staging/results.tar.gz" -C "$destination" \
  || fail "could not unpack the results into $destination."

# run-benchmarks.sh's own failures (PostgreSQL did not start, the build failed, the host crashed)
# become 5, so they cannot be mistaken for this script's 1, 129, 130 or 143.
if [ "$run_ended" = 1 ]; then
  case "$status" in
    0) ;;
    3) echo "run-benchmarks-cloud: benchmarks failed or nothing ran; see the end of $destination/bench.log." >&2 ;;
    *)
      echo "run-benchmarks-cloud: the run failed inside the sandbox (run-benchmarks.sh exited $status); see $destination/bench.log." >&2
      status=5
      ;;
  esac
fi

echo "run-benchmarks-cloud: exit $status; results in $destination" >&2
exit "$status"
