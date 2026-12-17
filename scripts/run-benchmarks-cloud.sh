#!/usr/bin/env bash
# Runs scripts/run-benchmarks.sh, unchanged, on a throwaway Docker cloud sandbox (sbx), so a published
# run does not depend on how busy the developer's machine is. Arguments after -- go to
# BenchmarkDotNet, for example:
#   scripts/run-benchmarks-cloud.sh -- --filter '*' --launchCount 3            # the published run
#   scripts/run-benchmarks-cloud.sh --size large -- --filter '*GetById*' --job short
#   scripts/run-benchmarks-cloud.sh -- --filter '*EndToEnd*.Torpor' '*EndToEnd*.DapperAot' \
#     '*.TorporStateless*' --runtimes nativeaot10.0                 # end-to-end under Native AOT
#   scripts/run-benchmarks-cloud.sh --compare main -- --filter '*Hydration*' # a gate against main
#
# Options:
#   --size micro|small|medium|large|xl  sandbox shape (default medium: 4 vCPU / 8 GiB). The PostgreSQL
#                                       container keeps run-benchmarks.sh's limits (2 CPUs, 2 GiB), so
#                                       medium leaves 2 vCPUs to the benchmark process, as locally.
#   --ttl DURATION                      hard deadline of the sandbox (default 4h, 6h for Native AOT,
#                                       times --rounds with --compare); on timeout the sandbox is
#                                       deleted, never left billing. It also ends a run that takes
#                                       longer, so give long runs a longer TTL.
#   --compare REF                       A/B mode, for gates that compare a branch with main: runs the
#                                       same arguments on REF (base) and HEAD (head) in ONE sandbox,
#                                       interleaved, so both sides share the machine. Rounds alternate
#                                       which side goes first (base, head, head, base, ...). Each run
#                                       is a full run-benchmarks.sh (its own fresh PostgreSQL
#                                       container: the two refs may differ in schema). It costs about
#                                       2 x --rounds single runs of sandbox time. Fails (exit 2) when
#                                       the refs pin different SDK or runtime versions. Results land
#                                       in .../<sandbox name>/{base,head}/round-N/, and
#                                       scripts/compare-benchmarks.sh prints the P50 summary at the end
#                                       (also saved as summary.md).
#   --rounds N                          rounds of --compare (default 2); each round runs both sides.
#
# Native AOT: when --runtimes names a nativeaot moniker (--runtimes nativeaot10.0, -r nativeaot10.0,
# -rnativeaot10.0 or --runtimes=nativeaot10.0; jobs declared in code are not detected), the sandbox
# also installs clang and zlib1g-dev, the toolchain the ILCompiler links with; JIT runs skip that
# step. Each AOT benchmark is compiled natively for minutes, so the default --ttl rises to 6h.
# --artifacts (-a) is rejected: results always come back from the default folder.
#
# Requires a signed-in sbx (run "sbx login" once in a terminal). The sandbox runs the image of the
# "shell" kit, pinned by digest in scripts/lib/sbx-cloud.sh (alongside the verified dotnet-install.sh
# SHA-256; see CONTRIBUTING.md for renewals), on linux/amd64, receives the committed HEAD
# (git archive, so uncommitted changes are not benchmarked; with --compare also REF), installs the
# SDK of HEAD's global.json plus the runtime of HEAD's benchmark project, and runs the suite with
# PostgreSQL in Docker inside the sandbox.
# Results land in BenchmarkDotNet.Artifacts/cloud/<sandbox name>/ (git-ignored). The sandbox is
# removed on exit, on failure, on Ctrl+C and on a closed terminal; only SIGKILL skips that, and then
# the TTL deletes it.
#
# Exit status: 0 measured, 1 local or sandbox failure, 2 bad argument, 3 benchmarks failed or nothing
# ran (on either side with --compare), 4 sandbox not removed (over any other status), 5 the run failed
# inside the sandbox, 129/130/143 hang-up, Ctrl+C or TERM. CONTRIBUTING.md ("Run the benchmarks")
# lists every case behind each code.
set -euo pipefail

script_dir="$(cd "$(dirname "$0")" && pwd)"
SBX_SCRIPT_NAME="run-benchmarks-cloud"
SBX_ROOT="$(cd "$script_dir/.." && pwd)"

# shellcheck source=scripts/lib/sbx-cloud.sh
source "$script_dir/lib/sbx-cloud.sh"

size="medium"
SBX_TTL=""
ttl_given=0
compare=""
compare_given=0
rounds=2
rounds_given=0
poll_seconds=30
aot=0
runtimes=0

# From the commit the sandbox receives, not from the working tree. Extracted without `| head` to
# avoid SIGPIPE under `set -o pipefail`.
runtime_channel_of() {
  local content matches
  content="$(git -C "$SBX_ROOT" show "$1:benchmarks/Torpor.Benchmarks/Torpor.Benchmarks.csproj")" \
    || fail "could not read Torpor.Benchmarks.csproj from $1."
  matches="$(sed -n 's/.*<TargetFramework>net\([0-9.]*\)<.*/\1/p' <<< "$content")"
  checked_version "the TargetFramework of Torpor.Benchmarks" "$1" "${matches%%$'\n'*}"
}

while [ $# -gt 0 ]; do
  case "$1" in
    --size | --ttl | --compare | --rounds)
      [ $# -ge 2 ] || usage

      case "$1" in
        --size) size="$2" ;;
        --ttl)
          SBX_TTL="$2"
          ttl_given=1
          ;;
        --compare)
          compare="$2"
          compare_given=1
          ;;
        --rounds)
          rounds="$2"
          rounds_given=1
          ;;
      esac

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

sbx_size_shape "$size"

[ $# -gt 0 ] || fail "pass the BenchmarkDotNet arguments after --." 2

# An empty --compare (an unset variable) must not fall back to a single run.
if [ "$compare_given" = 1 ] && [ -z "$compare" ]; then
  fail "--compare takes a commit, branch or tag." 2
elif [ -z "$compare" ]; then
  [ "$rounds_given" = 0 ] || fail "--rounds needs --compare." 2
elif [[ ! "$rounds" =~ ^[1-9][0-9]{0,1}$ ]]; then
  fail "--rounds takes a number of rounds from 1 to 99." 2
fi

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

# A compare run is 2 x --rounds runs of the suite: each run keeps half of a single run's default.
if [ "$ttl_given" = 0 ]; then
  ttl_hours=4
  [ "$aot" = 0 ] || ttl_hours=6
  [ -z "$compare" ] || ttl_hours=$((ttl_hours * rounds))
  SBX_TTL="${ttl_hours}h"
fi

SBX_TTL_TOTAL="$(ttl_seconds "$SBX_TTL")" || exit 2

if [ -n "$(git -C "$SBX_ROOT" status --porcelain)" ]; then
  echo "run-benchmarks-cloud: uncommitted changes are not benchmarked; the sandbox gets HEAD." >&2
fi

head_commit="$(git -C "$SBX_ROOT" rev-parse --verify HEAD)" || fail "could not resolve HEAD."
sdk_version="$(sdk_version_of "$head_commit")"
runtime_channel="$(runtime_channel_of "$head_commit")"

# The source trees the sandbox receives, each from one commit, and the runs over them, in order: the
# tree, the results folder (relative to the run's results) and a label for its log.
if [ -z "$compare" ]; then
  trees=(torpor)
  commits=("$head_commit")
  plan="torpor ."
else
  # Not an option of git: a ref starting with a dash would be parsed as one.
  [[ "$compare" != -* ]] || fail "--compare takes a commit, branch or tag." 2
  base_commit="$(git -C "$SBX_ROOT" rev-parse --verify --quiet "$compare^{commit}")" \
    || fail "--compare: '$compare' is not a commit here (fetch it first?)." 2

  base_sdk="$(sdk_version_of "$base_commit")"
  base_runtime="$(runtime_channel_of "$base_commit")"

  if [ "$base_sdk" != "$sdk_version" ] || [ "$base_runtime" != "$runtime_channel" ]; then
    fail "--compare: $compare pins SDK $base_sdk and runtime $base_runtime, HEAD pins SDK $sdk_version and runtime $runtime_channel; one sandbox cannot run both alike. Compare refs that pin the same versions." 2
  fi

  trees=(torpor-base torpor-head)
  commits=("$base_commit" "$head_commit")
  plan=""

  # Odd rounds run base first, even rounds head first, so a drift of the machine over the run does
  # not always favour the same side.
  for ((round = 1; round <= rounds; round++)); do
    base_run="torpor-base base/round-$round base ${base_commit:0:12}, round $round of $rounds"
    head_run="torpor-head head/round-$round head ${head_commit:0:12}, round $round of $rounds"

    if [ $((round % 2)) = 1 ]; then
      plan+="$base_run"$'\n'"$head_run"$'\n'
    else
      plan+="$head_run"$'\n'"$base_run"$'\n'
    fi
  done
fi

# Unique per invocation: cleanup may remove by name, so two runs must never share one.
SBX_NAME="torpor-bench-$(date -u +%Y%m%d-%H%M%S)-$$-$RANDOM"
sbx_install_traps

if [ -n "$compare" ]; then
  echo "run-benchmarks-cloud: comparing $compare (${base_commit:0:12}) with HEAD (${head_commit:0:12}), $rounds rounds" >&2
fi

echo "run-benchmarks-cloud: creating $SBX_NAME ($size, linux/amd64, ttl $SBX_TTL)" >&2

sbx_create "$aot"

unpack=""

for index in "${!trees[@]}"; do
  tree="${trees[$index]}"
  sbx_upload_tree "${commits[$index]}" "$tree"
  unpack+="mkdir -p ~/$tree && tar xzf ~/$tree.tar.gz -C ~/$tree && rm -f ~/$tree.tar.gz"$'\n'
done

extra_aot_setup=""
if [ "$aot" = 1 ]; then
  # BenchmarkDotNet 0.15.8 writes the dnceng feed (pkgs.dev.azure.com) into the NuGet.Config of its
  # generated NativeAOT project, as source nativeAotNuGetFeed; an unreachable source fails that
  # restore. The ILCompiler of a GA SDK comes from nuget.org, so the user configuration disables
  # the feed instead of opening the host. Coupled to BenchmarkDotNet: a new key name re-enables
  # the feed, and a generated config with <clear/> (written when its toolchain sets
  # useNuGetClearTag, which the command line does not) would also drop the nuget.org source here.
  extra_aot_setup="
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
NUGET"
fi

sbx_setup_sandbox "$sdk_version" "$runtime_channel" "$aot" "$unpack" "$extra_aot_setup"

# The run script, written here and uploaded: its values are quoted with %q, its body is literal. Each
# run of the plan writes its log and moves its BenchmarkDotNet.Artifacts into ~/results/<folder>, so
# the next run of the same tree starts clean. A run that exits 3 (NA, nothing ran) does not stop the
# plan; any other failure does, and becomes the exit status. ~/current names the log being written.
{
  echo '#!/bin/bash'
  printf 'name=%q size=%q plan=%q\n' "$SBX_NAME" "$size" "$plan"
  printf 'arguments=('
  printf '%q ' "$@"
  printf ')\n'
  cat << 'SCRIPT'
export PATH=$HOME/.dotnet:$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 HUSKY=0
machine="// Sandbox: $name, $size ($(nproc) vCPUs, $(free -g | awk '/^Mem:/ {print $2}') GiB), $(lscpu | sed -n 's/^Model name: *//p'), $(sed -n 's/^PRETTY_NAME=//p' /etc/os-release)"
outcome=0

while read -r tree folder label; do
  [ -n "$tree" ] || continue
  results="$HOME/results/$folder"
  mkdir -p "$results"
  echo "$results/bench.log" > ~/current.tmp && mv ~/current.tmp ~/current
  status=0
  {
    echo "$machine"
    [ -z "$label" ] || echo "// Side: $label"
    cd ~/"$tree" && scripts/run-benchmarks.sh "${arguments[@]}"
  } > "$results/bench.log" 2>&1 < /dev/null || status=$?

  if [ -d ~/"$tree"/BenchmarkDotNet.Artifacts ]; then
    mv ~/"$tree"/BenchmarkDotNet.Artifacts "$results/"
  fi

  case "$status" in
    0) ;;
    3) outcome=3 ;;
    *)
      outcome=$status
      break
      ;;
  esac
done <<< "$plan"

echo "TORPOR_EXIT=$outcome" > ~/bench.exit.tmp && mv ~/bench.exit.tmp ~/bench.exit
SCRIPT
} > "$SBX_STAGING/run.sh"

sbx_start_detached "$SBX_STAGING/run.sh"

echo "run-benchmarks-cloud: running on $SBX_SANDBOX; polling every ${poll_seconds}s" >&2

# shellcheck disable=SC2016 # expands inside the sandbox
sbx_poll_until_done "$poll_seconds" '$HOME/bench.exit' \
  'log="$(cat ~/current 2> /dev/null)"; folder="${log#$HOME/results/}"; folder="${folder%bench.log}"
   printf "%s" "${folder:+[${folder%/}] }"; tail -n 1 "$log" 2> /dev/null'

destination="$SBX_ROOT/BenchmarkDotNet.Artifacts/cloud/$SBX_NAME"
logs="$destination/bench.log"
[ -z "$compare" ] || logs="the bench.log of each run under $destination"

# A run that stopped midway left its BenchmarkDotNet.Artifacts in its tree: copied next to its log.
package_cmd="
  mkdir -p ~/results
  log=\"\$(cat ~/current 2> /dev/null || echo ~/results/bench.log)\"
  for tree in ${trees[*]}; do
    if [ -d ~/\$tree/BenchmarkDotNet.Artifacts ]; then cp -r ~/\$tree/BenchmarkDotNet.Artifacts \"\$(dirname \"\$log\")/\"; fi
  done
  tar czf ~/results.tar.gz -C ~/results .
"

if [ "$SBX_TIMED_OUT" = 1 ]; then
  if sbx_download_results "$destination" "$package_cmd"; then
    fail "the --ttl of $SBX_TTL elapsed before the run ended (logs copied to $destination); rerun with a longer --ttl."
  fi

  fail "the --ttl of $SBX_TTL elapsed before the run ended; rerun with a longer --ttl."
fi

sbx_download_results "$destination" "$package_cmd" || exit 1

# The summary is a report, not a verdict: its failure (no P50 to read) does not change the status.
if [ -n "$compare" ]; then
  "$SBX_ROOT/scripts/compare-benchmarks.sh" "$destination" | tee "$destination/summary.md" \
    || echo "run-benchmarks-cloud: could not summarize $destination." >&2
fi

status="$SBX_RUN_STATUS"

# run-benchmarks.sh's own failures (PostgreSQL did not start, the build failed, the host crashed)
# become 5, so they cannot be mistaken for this script's 1, 129, 130 or 143.
if [ "$SBX_RUN_ENDED" = 1 ]; then
  case "$status" in
    0) ;;
    3) echo "run-benchmarks-cloud: benchmarks failed or nothing ran; see the end of $logs." >&2 ;;
    *)
      echo "run-benchmarks-cloud: the run failed inside the sandbox (run-benchmarks.sh exited $status); see $logs." >&2
      status=5
      ;;
  esac
fi

echo "run-benchmarks-cloud: exit $status; results in $destination" >&2
exit "$status"
