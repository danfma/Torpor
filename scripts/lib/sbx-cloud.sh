#!/usr/bin/env bash
# Shared cloud sandbox lifecycle, upload, setup, polling and result extraction for
# scripts/test-cloud.sh and scripts/run-benchmarks-cloud.sh (sourced, never executed directly).
#
# Pinned dependencies (pinned for reproducibility and fail-closed verification):
#   - SBX_CLOUD_IMAGE: "shell" kit OCI digest (avoids surprise image drift and CLI descriptor breaks).
#     Renew with: docker buildx imagetools inspect docker.io/sbx/shell:latest (or sbx docs/registry)
#     and update SBX_CLOUD_IMAGE below.
#   - SBX_DOTNET_INSTALL_SHA256: SHA-256 checksum of Microsoft's dotnet-install.sh, verified inside
#     the sandbox before executing it; a mismatch fails closed before running any downloaded code.
#     Renew by downloading SBX_DOTNET_INSTALL_URL, reviewing the diff, computing `sha256sum`, and
#     updating SBX_DOTNET_INSTALL_SHA256 below (see CONTRIBUTING.md, "Pinned sandbox and test
#     dependencies").
#   - postgres:18-alpine is pinned by multi-arch OCI digest in scripts/test-npgsql-aot.sh (validated
#     across all test fixtures by scripts/check-postgres-image.sh); run-benchmarks.sh keeps
#     postgres:17-alpine for historical comparability with earlier benchmark notes.

# shellcheck disable=SC2034 # shared constants and state used by callers that source this library
SBX_CLOUD_IMAGE="docker.io/sbx/shell@sha256:7eec7a4de30a52cb51661b30d29392fa793bd56c048d0db28144219972d1f4bb"
SBX_DOTNET_INSTALL_URL="https://builds.dotnet.microsoft.com/dotnet/scripts/v1/dotnet-install.sh"
SBX_DOTNET_INSTALL_SHA256="082f7685e156738a1b2e2ed8381a621870d4ce8e8c59278034556f05c186eb2e"

SBX_SCRIPT_NAME="${SBX_SCRIPT_NAME:-sbx-cloud}"
SBX_ROOT="${SBX_ROOT:-}"
SBX_TTL="${SBX_TTL:-}"
SBX_TTL_TOTAL="${SBX_TTL_TOTAL:-0}"
SBX_NAME="${SBX_NAME:-}"
SBX_SANDBOX="${SBX_SANDBOX:-}"
SBX_CREATING="${SBX_CREATING:-0}"
SBX_STAGING="${SBX_STAGING:-}"
SBX_DEADLINE="${SBX_DEADLINE:-0}"
SBX_SHAPE=()
SBX_RUN_STATUS=""
SBX_RUN_ENDED=0
SBX_TIMED_OUT=0

fail() {
  echo "$SBX_SCRIPT_NAME: $1" >&2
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

  # 10#: a leading zero (08m) is decimal, not octal.
  seconds=$((10#${BASH_REMATCH[2]:-0} * 3600 + 10#${BASH_REMATCH[4]:-0} * 60 + 10#${BASH_REMATCH[6]:-0}))

  if [ "$seconds" -le 0 ]; then
    fail "--ttl must be longer than zero." 2
  fi

  echo "$seconds"
}

sbx_size_shape() {
  case "$1" in
    micro) SBX_SHAPE=(--cpus 1 --memory 2g) ;;
    small) SBX_SHAPE=(--cpus 2 --memory 4g) ;;
    medium) SBX_SHAPE=(--cpus 4 --memory 8g) ;;
    large) SBX_SHAPE=(--cpus 8 --memory 16g) ;;
    xl) SBX_SHAPE=(--cpus 16 --memory 32g) ;;
    *) usage 2 ;;
  esac
}

# A value read from a commit that is interpolated into the sandbox's shell: digits, letters, dots
# and dashes only.
checked_version() {
  if [[ ! "$3" =~ ^[0-9][0-9A-Za-z.-]*$ ]]; then
    fail "could not read $1 from $2 (got '$3')."
  fi

  echo "$3"
}

# From the commit the sandbox receives, not from the working tree. Extracted without `| head` to
# avoid SIGPIPE under `set -o pipefail` when `head` closes the pipe early.
sdk_version_of() {
  local content matches
  content="$(git -C "$SBX_ROOT" show "$1:global.json")" || fail "could not read global.json from $1."
  matches="$(sed -n 's/.*"version": *"\([^"]*\)".*/\1/p' <<< "$content")"
  checked_version "the SDK version of global.json" "$1" "${matches%%$'\n'*}"
}

# Derives the secondary .NET runtime channel from the same explicit source CI uses
# (.github/workflows/ci.yml's SECONDARY_DOTNET_VERSION, falling back to dotnet-version on older refs).
ci_runtime_channel_of() {
  local content matches=""
  content="$(git -C "$SBX_ROOT" show "$1:.github/workflows/ci.yml")" \
    || fail "could not read .github/workflows/ci.yml from $1."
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

  checked_version "SECONDARY_DOTNET_VERSION in .github/workflows/ci.yml" "$1" "${matches%%$'\n'*}"
}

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

# shellcheck disable=SC2329 # called through patiently
remove_sandbox() {
  sbx --cloud rm --force "$1" > /dev/null 2>&1 < /dev/null
}

# Removal is confirmed only by a listing that succeeds and shows neither the name nor the ID: sbx 0.55
# reports success when removing an unknown ID, so a successful rm proves nothing.
# shellcheck disable=SC2329 # called through patiently
sandbox_absent() {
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

  # A second Ctrl+C must not interrupt the removal.
  trap '' INT TERM HUP

  # By name when create was interrupted before it reported the ID.
  if [ -z "$target" ] && [ "$SBX_CREATING" = 1 ]; then
    target="$SBX_NAME"
  fi

  # A sandbox left behind bills until its TTL: exit 4 over any other status, so it is never missed.
  # Removal by name fails when create never registered it; the listing then decides.
  if [ -n "$target" ]; then
    patiently remove_sandbox "$target" || true

    if [ "$target" != "$SBX_NAME" ] && ! sandbox_absent; then
      patiently remove_sandbox "$SBX_NAME" || true
    fi

    if ! patiently sandbox_absent; then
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

remote() {
  sbx --cloud exec "$SBX_SANDBOX" bash -c "$1" < /dev/null
}

sbx_preflight() {
  command -v sbx > /dev/null 2>&1 || fail "sbx is not installed or not on PATH."
  sbx --cloud ls --format json > /dev/null 2>&1 < /dev/null \
    || fail "could not list cloud sandboxes (check 'sbx login')."
}

sbx_create() {
  local aot="$1" margin created sandbox_matches
  local allowed=(
    deb.debian.org security.debian.org
    builds.dotnet.microsoft.com
    api.nuget.org '*.nuget.org'
    # Image blobs come from the CDN host; a wildcard matches one label only, so it is named in full.
    registry-1.docker.io auth.docker.io '*.docker.io' production.cloudfront.docker.com
  )
  local network=()

  sbx_preflight

  # The image's base libraries (libc6, zlib1g, gcc-14-base, libcrypt1...) are Docker Hardened Images
  # rebuilds (versions ending in +dhiN), and Debian's -dev packages depend on the exact Debian builds,
  # so clang cannot come from deb.debian.org. dhi.io, the image's own apt source (signed with a keyring
  # the image ships), has the matching -dev builds. Only AOT runs reach it, so JIT runs keep their setup.
  if [ "$aot" = 1 ]; then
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
  )" || fail "sbx could not create the sandbox."

  sandbox_matches="$(grep -oE 'sbx_[a-z0-9]+' <<< "$created" || true)"
  SBX_SANDBOX="${sandbox_matches%%$'\n'*}"
  [ -n "$SBX_SANDBOX" ] || fail "sbx did not report a sandbox ID."
}

sbx_upload_tree() {
  local commit="$1" tree="$2"

  git -C "$SBX_ROOT" archive --format=tar.gz -o "$SBX_STAGING/$tree.tar.gz" "$commit" \
    || fail "could not archive $commit."
  sbx --cloud cp "$SBX_STAGING/$tree.tar.gz" "$SBX_SANDBOX:/home/agent/$tree.tar.gz" > /dev/null < /dev/null \
    || fail "could not upload the source to $SBX_SANDBOX."
}

sbx_setup_sandbox() {
  local sdk_version="$1" runtime_channel="$2" aot="$3" unpack_commands="$4" extra_setup="${5:-}"

  # The image (Docker Hardened Images, Debian) lacks hostname and logger, which some dpkg
  # post-install scripts call; install them first. On any setup failure the EXIT trap dumps the log.
  remote "
    set -e
    setup_log=/tmp/torpor-setup.log
    trap 'code=\$?; if [ \$code -ne 0 ] && [ -f \"\$setup_log\" ]; then cat \"\$setup_log\" >&2; fi' EXIT
    {
      mkdir -p ~/results
      $unpack_commands
      sudo apt-get update -qq || true
      sudo DEBIAN_FRONTEND=noninteractive apt-get \
        -o Dpkg::Options::=--force-confdef -o Dpkg::Options::=--force-confold \
        install -y -qq hostname bsdutils
      icu=\$(apt-cache search --names-only '^libicu[0-9]+\$' | cut -d ' ' -f 1 | sort -V | tail -n 1)
      sudo DEBIAN_FRONTEND=noninteractive apt-get \
        -o Dpkg::Options::=--force-confdef -o Dpkg::Options::=--force-confold \
        install -y -qq curl ca-certificates \"\$icu\"
      curl -fsSL '$SBX_DOTNET_INSTALL_URL' -o /tmp/dotnet-install.sh
      actual_sha256=\$(sha256sum /tmp/dotnet-install.sh | awk '{print \$1}')
      if [ \"\$actual_sha256\" != '$SBX_DOTNET_INSTALL_SHA256' ]; then
        {
          echo '$SBX_SCRIPT_NAME: $SBX_DOTNET_INSTALL_URL SHA-256 mismatch (failing closed).'
          echo 'Expected: $SBX_DOTNET_INSTALL_SHA256'
          echo \"Actual:   \$actual_sha256\"
          echo 'Inspect the upstream script, verify the change, update SBX_DOTNET_INSTALL_SHA256 in scripts/lib/sbx-cloud.sh, and see CONTRIBUTING.md.'
        } >&2
        rm -f /tmp/dotnet-install.sh
        exit 1
      fi
      bash /tmp/dotnet-install.sh --version '$sdk_version' --install-dir ~/.dotnet
      bash /tmp/dotnet-install.sh --channel '$runtime_channel' --runtime dotnet --install-dir ~/.dotnet
      rm -f /tmp/dotnet-install.sh
      if [ '$aot' = 1 ]; then
        sudo DEBIAN_FRONTEND=noninteractive apt-get \
          -o Dpkg::Options::=--force-confdef -o Dpkg::Options::=--force-confold \
          install -y -qq --no-install-recommends clang zlib1g-dev
      fi
      $extra_setup
      docker info
    } > \"\$setup_log\" 2>&1
    rm -f \"\$setup_log\"
  " || fail "could not set up $SBX_SANDBOX (packages, .NET or Docker)."
}

# Detached inside the sandbox: an exec session may drop during a run of an hour or more. `disown`
# ensures a closed SSH/exec channel never sends SIGHUP to the background runner.
sbx_start_detached() {
  local local_run_script="$1"

  sbx --cloud cp "$local_run_script" "$SBX_SANDBOX:/home/agent/run.sh" > /dev/null < /dev/null \
    || fail "could not upload the run script to $SBX_SANDBOX."
  remote "
    chmod +x ~/run.sh
    nohup ~/run.sh > /dev/null 2>&1 < /dev/null &
    pid=\$!
    echo \"\$pid\" > ~/run.pid
    disown \"\$pid\" 2> /dev/null || disown || true
  " || fail "could not start the run on $SBX_SANDBOX."
}

sbx_read_exit_file() {
  local exit_file="$1" raw=""

  # shellcheck disable=SC2016 # $exit_file expands inside the remote shell
  raw="$(
    patiently remote "if [ -f $exit_file ]; then cat $exit_file; fi" 2> /dev/null \
      | sed -n 's/^TORPOR_EXIT=\([0-9]\{1,3\}\)$/\1/p'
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
    pause "$poll_seconds"

    state="$(
      remote "if [ -f $exit_file ]; then echo TORPOR_STATE=done;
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
        remote "$progress_cmd" 2> /dev/null | cut -c1-160 >&2 || true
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
        [ "$failed_polls" -lt 5 ] || fail "lost contact with $SBX_SANDBOX (deleted by its TTL?)."
        ;;
    esac

    if [ -z "$SBX_RUN_STATUS" ] && [ "$(date +%s)" -ge "$SBX_DEADLINE" ]; then
      SBX_TIMED_OUT=1
      break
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

  mkdir -p "$(dirname "$destination")"
  if ! mv "$unpack_dir" "$destination"; then
    rm -rf "$unpack_dir"
    echo "$SBX_SCRIPT_NAME: could not place the results in $destination." >&2
    return 1
  fi
}

sbx_download_results() {
  local destination="$1" package_cmd="$2"

  if ! patiently remote "$package_cmd"; then
    echo "$SBX_SCRIPT_NAME: could not package the results in the sandbox." >&2
    return 1
  fi

  if ! patiently sbx --cloud cp "$SBX_SANDBOX:/home/agent/results.tar.gz" "$SBX_STAGING/results.tar.gz" \
    > /dev/null < /dev/null; then
    echo "$SBX_SCRIPT_NAME: could not download the results." >&2
    return 1
  fi

  sbx_unpack_tarball "$SBX_STAGING/results.tar.gz" "$destination"
}
