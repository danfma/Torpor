#!/usr/bin/env bash
# Packs Torpor and Torpor.Npgsql and builds the applications of tests/PackageConsumers against the
# packed packages, outside this repository's build, in the layouts of ADR-0006, Decision 7
# ("Packaging"): a direct Torpor reference, a Torpor.Npgsql-only project, an application over an
# infrastructure project, a project that sets InterceptorsNamespaces without appending, and a
# direct reference that excludes the package's analyzer assets.
#
# For every project it asserts that exactly one Torpor.Generators analyzer reached the compiler,
# and for every application that it runs: a Transformers.AliasToBean<T>() call the generator did
# not replace throws, so exit code 0 means every call site was intercepted.
#
# A nuspec only shows what a package declares; what a consumer imports is decided by the SDK
# (tasks/lessons.md, 2026-12-04). Used by the build job of ci.yml. Usage: scripts/test-package-consumers.sh
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
work="$(mktemp -d "${TMPDIR:-/tmp}/torpor-package-consumers.XXXXXX")"
# A version of its own per run, so no earlier run's package can be served from a cache.
version="0.0.0-consumers.$(date +%s).$$"

trap 'rm -rf "$work"' EXIT

fail() {
  echo "test-package-consumers: $1" >&2
  exit 1
}

for package in Torpor Torpor.Npgsql; do
  dotnet pack "$root/src/$package" -c Release -p:Version="$version" -o "$work/feed" > "$work/pack-$package.log" 2>&1 \
    || { cat "$work/pack-$package.log" >&2; fail "packing $package failed."; }
done

unzip -Z1 "$work/feed/Torpor.$version.nupkg" > "$work/torpor-files.txt"

for file in build/Torpor.targets buildTransitive/Torpor.targets analyzers/dotnet/cs/Torpor.Generators.dll; do
  grep -qx "$file" "$work/torpor-files.txt" || fail "the Torpor package does not contain $file."
done

cp -R "$root/tests/PackageConsumers" "$work/consumers"

# The local feed first, nuget.org for the dependencies (Npgsql); packages are extracted into a
# folder of this run only.
cat > "$work/consumers/NuGet.config" << CONFIG
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <config>
    <add key="globalPackagesFolder" value="$work/packages" />
  </config>
  <packageSources>
    <clear />
    <add key="torpor-local" value="$work/feed" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
</configuration>
CONFIG

# Builds and runs one application, then checks the generator count of each of its projects.
consume() {
  local application="$1"
  shift

  local name
  name="$(basename "$application")"

  dotnet build "$work/consumers/$application" -c Release -p:TorporVersion="$version" > "$work/$name.build.log" 2>&1 \
    || { cat "$work/$name.build.log" >&2; fail "$application did not build against the packed packages."; }

  grep -q " 0 Warning(s)" "$work/$name.build.log" \
    || { cat "$work/$name.build.log" >&2; fail "$application built with warnings."; }

  for project in "$application" "$@"; do
    local recorded="$work/consumers/$project/torpor-generators.txt"
    local count

    [ -f "$recorded" ] || fail "$project recorded no analyzer list."
    count="$(grep -c . "$recorded" || true)"

    if [ "$count" != "1" ]; then
      cat "$recorded" >&2
      fail "$project received $count Torpor.Generators analyzers; expected exactly 1."
    fi
  done

  local output
  output="$(dotnet "$work/consumers/$application/bin/Release/net10.0/$name.dll" 2>&1)" \
    || { echo "$output" >&2; fail "$application failed: a call was not intercepted."; }

  echo "$application: $(echo "$output" | tr '\n' ' ')"
  echo "$output" | grep -q "^intercepted " || fail "$application printed no intercepted call."
}

consume Direct
consume AdapterOnly
consume Layered/App Layered/Infrastructure
consume OwnInterceptors
consume WithoutAnalyzerAssets

# The layered application intercepts its own call and the one in the mapping project.
[ "$(dotnet "$work/consumers/Layered/App/bin/Release/net10.0/App.dll" | grep -c "^intercepted ")" = "2" ] \
  || fail "Layered/App did not intercept both call sites."

echo "test-package-consumers: every consumer intercepted its calls with exactly one generator."
