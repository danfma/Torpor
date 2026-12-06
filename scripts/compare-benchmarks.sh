#!/usr/bin/env bash
# Prints, per benchmark row, the P50 of each round for base and head, the median of the rounds on
# each side and the delta of head's median against base's, as a Markdown table. It reads the layout
# that scripts/run-benchmarks-cloud.sh --compare writes:
#   scripts/compare-benchmarks.sh BenchmarkDotNet.Artifacts/cloud/<sandbox name>
#   <folder>/{base,head}/round-N/BenchmarkDotNet.Artifacts/results/*-report-github.md
# A row is the benchmark class plus every column left of Mean (Method, Job, Runtime, parameters).
# NA marks a round without a P50 (the benchmark failed); a median over an NA round is NA. A row
# measured on one side only shows - on the other. Exit status: 0 printed, 1 no P50 found, 2 bad usage.
set -euo pipefail

if [ $# -ne 1 ] || [ ! -d "$1" ]; then
  sed -n '2,/^set -euo/p' "$0" | grep '^#' | sed 's/^# \{0,1\}//' >&2
  exit 2
fi

folder="${1%/}"
rounds=0

for round_folder in "$folder"/base/round-* "$folder"/head/round-*; do
  [ -d "$round_folder" ] || continue
  round="${round_folder##*/round-}"
  [[ "$round" =~ ^[1-9][0-9]*$ ]] || continue # round-old, round-1.bak: not a round
  [ "$round" -le "$rounds" ] || rounds="$round"
done

reports=()

for report in "$folder"/base/round-*/BenchmarkDotNet.Artifacts/results/*-report-github.md \
  "$folder"/head/round-*/BenchmarkDotNet.Artifacts/results/*-report-github.md; do
  round="${report%/BenchmarkDotNet.Artifacts/results/*}"
  round="${round##*/round-}"
  [[ "$round" =~ ^[1-9][0-9]*$ ]] && [ -f "$report" ] && reports+=("$report")
done

if [ "${#reports[@]}" = 0 ]; then
  echo "compare-benchmarks: no BenchmarkDotNet reports under $folder/{base,head}/round-N." >&2
  exit 1
fi

# BWK awk (macOS) compatible: no gensub, asort or FPAT. LC_ALL=C: BenchmarkDotNet prints invariant
# numbers, which a comma-decimal locale (pt_BR) would truncate at the dot, and printf would write
# with a comma. The units still match byte for byte.
LC_ALL=C awk -v rounds="$rounds" -v prefix="$folder/" '
  function clean(text) {
    gsub(/\*\*/, "", text)
    gsub(/^[ \t]+|[ \t]+$/, "", text)
    return text
  }

  # "1,234.5 ns", "248.6 μs": BenchmarkDotNet prints the unit and a thousands separator.
  function nanoseconds(text, parts) {
    text = clean(text)
    gsub(/,/, "", text)
    if (split(text, parts, " ") != 2 || parts[1] !~ /^[0-9]+(\.[0-9]+)?$/) return "NA"
    if (parts[2] == "ns") return parts[1] + 0
    if (parts[2] == "μs" || parts[2] == "µs" || parts[2] == "us") return parts[1] * 1e3
    if (parts[2] == "ms") return parts[1] * 1e6
    if (parts[2] == "s") return parts[1] * 1e9
    return "NA"
  }

  function median(key, side, round, count, values, i, j, swap) {
    count = 0
    for (round = 1; round <= rounds; round++) {
      if (!((key, side, round) in p50) || p50[key, side, round] == "NA") return "NA"
      values[++count] = p50[key, side, round]
    }
    for (i = 2; i <= count; i++)
      for (j = i; j > 1 && values[j - 1] > values[j]; j--) {
        swap = values[j]; values[j] = values[j - 1]; values[j - 1] = swap
      }
    return count % 2 ? values[(count + 1) / 2] : (values[count / 2] + values[count / 2 + 1]) / 2
  }

  function shown(key, side, round) {
    if (!((key, side, round) in p50)) return "-"
    if (p50[key, side, round] == "NA") return "NA"
    return sprintf("%.4g", p50[key, side, round] / scale)
  }

  FNR == 1 {
    columns = 0
    path = substr(FILENAME, length(prefix) + 1)
    depth = split(path, segments, "/")
    side = segments[1]
    round = segments[2]
    sub(/^round-/, "", round)
    type = segments[depth]
    sub(/-report-github\.md$/, "", type)
    sub(/.*\./, "", type)
  }

  /^\|/ {
    count = split($0, cells, "|")

    if (!columns) {
      columns = count
      mean = 0
      median_column = 0
      for (i = 2; i < count; i++) {
        names[i] = clean(cells[i])
        if (names[i] == "Mean" && !mean) mean = i
        if (names[i] == "P50") median_column = i
      }
      if (!mean || !median_column) {
        print "compare-benchmarks: " FILENAME " has no Mean or P50 column." > "/dev/stderr"
        columns = -1
      }
      next
    }

    if (columns < 0 || $0 ~ /^\|[-: |]+$/ || clean(cells[2]) == "") next

    # A generated job ID (Job-ABCDEF) is left out: the characteristics that tell the jobs apart are
    # columns of their own. Named jobs (ShortRun, NativeAOT 10.0) stay.
    key = type "." clean(cells[2])
    for (i = 3; i < mean; i++)
      if (names[i] != "Job" || clean(cells[i]) !~ /^Job-[A-Z0-9]+$/) key = key ", " names[i] "=" clean(cells[i])
    if (!(key in seen)) { seen[key] = 1; order[++rows] = key }
    p50[key, side, round] = nanoseconds(cells[median_column])
  }

  END {
    if (!rows) {
      print "compare-benchmarks: no benchmark rows with a P50." > "/dev/stderr"
      exit 1
    }

    line = "| P50 | Unit"
    rule = "|---|---"
    for (s = 1; s <= 2; s++)
      for (round = 1; round <= rounds; round++) {
        line = line " | " (s == 1 ? "base" : "head") " r" round
        rule = rule "|---:"
      }
    print line " | base median | head median | head vs base |"
    print rule "|---:|---:|---:|"

    for (r = 1; r <= rows; r++) {
      key = order[r]
      base = median(key, "base")
      head = median(key, "head")
      reference = base != "NA" ? base : head
      if (reference == "NA") { scale = 1; unit = "ns" }
      else if (reference >= 1e9) { scale = 1e9; unit = "s" }
      else if (reference >= 1e6) { scale = 1e6; unit = "ms" }
      else if (reference >= 1e3) { scale = 1e3; unit = "μs" }
      else { scale = 1; unit = "ns" }

      line = "| " key " | " unit
      for (s = 1; s <= 2; s++)
        for (round = 1; round <= rounds; round++)
          line = line " | " shown(key, s == 1 ? "base" : "head", round)

      line = line " | " (base == "NA" ? "NA" : sprintf("%.4g", base / scale))
      line = line " | " (head == "NA" ? "NA" : sprintf("%.4g", head / scale))
      line = line " | " (base == "NA" || head == "NA" || base == 0 ? "NA" : sprintf("%+.2f%%", (head - base) / base * 100))
      print line " |"
    }
  }
' "${reports[@]}"
