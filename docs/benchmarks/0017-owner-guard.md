# Benchmark 0017: the owner guard (ADR-0024)

Written on 2026-12-09, rewritten after fix round 1. **Development notes, not a public claim.**

ADR-0024 adds a guard phase to the flush. This note measures what a flush with nothing to write
pays for it, what a flush with one guard costs, and the ADR's own write benchmarks, against `7fbec32`
(`main` before the ADR).

## Method (and why it is not the cloud run Decision 7 names)

| Item | Value |
|---|---|
| Machine | the developer's Mac (Apple Silicon, arm64), shared and busy: the base drifts by up to 20% between launches in the second table. Not the cloud sandbox: `scripts/run-benchmarks-cloud.sh --compare` costs the owner's credits, so it was not used and the intervals are indicative |
| PostgreSQL | `postgres:17-alpine`, 2 CPUs, 2 GiB, a fresh container per run (`scripts/run-benchmarks.sh`) |
| .NET | runtime 10.0.15, Arm64 RyuJIT, BenchmarkDotNet `MemoryDiagnoser` |
| A/B | base = a temporary detached worktree of `7fbec32`, head = the branch; `benchmarks/` is byte-identical on both sides (`git diff 7fbec32 -- benchmarks` is empty); three rounds, base and head interleaved, each `--launchCount 1 --maxIterationCount 20` |
| Allocation | 0 B on both sides in every clean-flush row |

Cells are the mean of the three launches, plus or minus the standard deviation of the three, in ns.

## Table 1: the ADR's filters, at head `8273c22`

`'*CascadePassBenchmarks*' '*InitializedBagFlushBenchmarks*' '*UnversionedLoadModifyFlush*' '*InsertMany*'`.
`CascadePassBenchmarks.FlushWithChanges` is the flush **with one guard**: it loads an order, adds a
line and flushes in a transaction, so head sends the guard (one `UPDATE` of the order, in its own
batch: one more round trip) and base does not. Its rows are database-bound and noisy (the control
`HandWrittenNpgsql` itself moved by +7%).

| Section | Method / params | base mean ns +/- sd (launches) | head mean ns +/- sd (launches) | delta |
|---|---|---|---|---|
| 0 | CascadePass/Job-PISHFC/Default/16/1 | 15.0 +/- 0.7 (15, 14, 16) | 17.2 +/- 0.1 (17, 17, 17) | +14.7% |
| 0 | CascadePass/Job-PISHFC/Default/16/100 | 418.3 +/- 12.9 (411, 411, 433) | 437.1 +/- 19.5 (427, 424, 460) | +4.5% |
| 0 | CascadePass/Job-PISHFC/Default/16/1000 | 5770.0 +/- 150.8 (5819, 5601, 5890) | 5871.1 +/- 45.9 (5820, 5907, 5886) | +1.8% |
| 0 | Flush/Job-PISHFC/Default/16/1 | 51.4 +/- 1.8 (51, 50, 53) | 54.5 +/- 0.3 (55, 54, 55) | +6.0% |
| 0 | Flush/Job-PISHFC/Default/16/100 | 1396.5 +/- 23.6 (1415, 1370, 1405) | 1479.6 +/- 89.0 (1582, 1418, 1439) | +6.0% |
| 0 | Flush/Job-PISHFC/Default/16/1000 | 16964.4 +/- 226.7 (17041, 16709, 17143) | 17222.9 +/- 403.0 (16851, 17651, 17167) | +1.5% |
| 0 | FlushWithChanges/Job-WBTMFB/1/1/1 | 1378686.7 +/- 640993.2 (2058306, 784986, 1292768) | 1999673.1 +/- 1074340.7 (1402803, 1356292, 3239924) | +45.0% |
| 0 | FlushWithChanges/Job-WBTMFB/1/1/100 | 1147509.9 +/- 242577.6 (1259687, 869146, 1313696) | 1557348.6 +/- 136273.7 (1529098, 1437414, 1705533) | +35.7% |
| 0 | FlushWithChanges/Job-WBTMFB/1/1/1000 | 1072837.0 +/- 106919.4 (1030132, 993870, 1194509) | 1921644.3 +/- 321483.2 (1786608, 1689704, 2288621) | +79.1% |
| 1 | Flush/1/10 | 159.9 +/- 6.2 (163, 153, 164) | 183.7 +/- 6.9 (178, 182, 191) | +14.9% |
| 1 | Flush/1/100 | 723.6 +/- 25.2 (752, 705, 713) | 732.1 +/- 14.6 (715, 742, 739) | +1.2% |
| 1 | Flush/100/10 | 9581.2 +/- 143.1 (9742, 9536, 9466) | 9801.6 +/- 209.3 (9617, 10029, 9758) | +2.3% |
| 1 | Flush/100/100 | 66946.7 +/- 398.9 (66718, 66715, 67407) | 68290.9 +/- 2040.0 (66885, 70631, 67357) | +2.0% |
| 1 | Flush/1000/10 | 96311.4 +/- 2303.3 (98695, 94098, 96141) | 96203.5 +/- 1625.9 (94486, 97719, 96406) | -0.1% |
| 1 | Flush/1000/100 | 764970.8 +/- 33267.1 (799984, 733781, 761147) | 830880.3 +/- 83205.7 (740807, 904870, 846964) | +8.6% |
| 2 | EfCoreCompiled/10 | 1544533.3 +/- 180360.4 (1726000, 1542300, 1365300) | 2025366.7 +/- 340111.8 (1639600, 2282000, 2154500) | +31.1% |
| 2 | EfCoreCompiled/100 | 5005800.0 +/- 526843.4 (4489400, 4985500, 5542500) | 4771766.7 +/- 229127.0 (4534200, 4991400, 4789700) | -4.7% |
| 2 | Torpor/10 | 849933.3 +/- 94586.5 (951400, 764200, 834200) | 889633.3 +/- 139829.7 (728700, 958800, 981400) | +4.7% |
| 2 | Torpor/100 | 3181700.0 +/- 467662.1 (3720900, 2937700, 2886500) | 2964566.7 +/- 350260.2 (2885200, 2660800, 3347700) | -6.8% |
| 2 | TorporPerCommand/10 | 3749066.7 +/- 160173.5 (3739300, 3594000, 3913900) | 3847166.7 +/- 449125.6 (3479100, 3714800, 4347600) | +2.6% |
| 2 | TorporPerCommand/100 | 33804866.7 +/- 2335086.5 (32851500, 32097300, 36465800) | 34718933.3 +/- 3680237.4 (31088900, 34620500, 38447400) | +2.7% |
| 3 | HandWrittenNpgsql | 851166.7 +/- 67651.5 (787500, 843800, 922200) | 911633.3 +/- 179686.2 (729900, 1089200, 915800) | +7.1% |
| 3 | Torpor | 881266.7 +/- 108946.1 (786500, 857000, 1000300) | 911866.7 +/- 180963.0 (735500, 903000, 1097100) | +3.5% |

- The clean-flush rows (`CascadePass`, `Flush`, `Flush/N/M`) of this table still showed +2 to +3 ns
  per flush; fix round 1 then removed the per-flush walk over the trackers (Table 2).
- `FlushWithChanges` (a guard) costs one extra statement and round trip: +0.4 to +0.9 ms here, inside
  a spread of more than 100% between launches, so read it as "one more round trip", not as a number.
- `UnversionedLoadModifyFlush` and `InsertMany` have no collection change and no guard; their moves
  (-23% to +31%) are the noise of the database round trips: the hand-written control moved by +7%.

## Table 2: the clean flush on the final tree (fix round 3)

`'*CascadePassBenchmarks.Flush' '*CascadePassBenchmarks.CascadePass' '*InitializedBagFlushBenchmarks*'`,
re-run after fix round 3 (guards are made due last and a rejected flush forgets every guard; the dirty
check has its own overload instead of a failing interface cast; the entry table clears a guard only
when one is flagged; `StepAfterGuards` is a constant again). Section 0 is `CascadePassBenchmarks` by N;
section 1 is `InitializedBagFlushBenchmarks` by N/members. The last two rows of section 1 have a
base launch of +50% to +150% above the other two (a busy machine), which is why they read as faster.

| Section | Method / params | base mean ns +/- sd (launches) | head mean ns +/- sd (launches) | delta |
|---|---|---|---|---|
| 0 | CascadePass/1 | 17.8 +/- 0.7 (17, 19, 17) | 19.3 +/- 2.3 (22, 18, 18) | +9.0% |
| 0 | CascadePass/100 | 483.2 +/- 1.4 (484, 484, 482) | 531.6 +/- 72.8 (616, 489, 490) | +10.0% |
| 0 | CascadePass/1000 | 6693.9 +/- 34.5 (6702, 6656, 6723) | 6717.1 +/- 49.1 (6774, 6691, 6687) | +0.3% |
| 0 | Flush/1 | 58.7 +/- 0.5 (59, 58, 58) | 62.4 +/- 0.3 (62, 62, 63) | +6.2% |
| 0 | Flush/100 | 1623.0 +/- 4.3 (1619, 1623, 1627) | 1672.2 +/- 22.5 (1698, 1657, 1662) | +3.0% |
| 0 | Flush/1000 | 19862.8 +/- 115.0 (19840, 19987, 19761) | 20544.3 +/- 1196.7 (20287, 19497, 21849) | +3.4% |
| 1 | Flush/1/10 | 187.2 +/- 5.9 (193, 182, 187) | 206.7 +/- 6.6 (204, 202, 214) | +10.4% |
| 1 | Flush/1/100 | 848.7 +/- 20.6 (872, 835, 839) | 859.3 +/- 5.2 (865, 855, 858) | +1.2% |
| 1 | Flush/100/10 | 11110.6 +/- 122.2 (11251, 11030, 11051) | 11527.2 +/- 391.7 (11446, 11182, 11953) | +3.7% |
| 1 | Flush/100/100 | 77590.7 +/- 539.1 (78213, 77283, 77276) | 80728.5 +/- 4648.7 (86096, 77981, 78109) | +4.0% |
| 1 | Flush/1000/10 | 125153.1 +/- 23683.0 (152500, 111593, 111367) | 113694.3 +/- 3630.9 (117886, 111664, 111533) | -9.2% |
| 1 | Flush/1000/100 | 1320530.2 +/- 775321.2 (2215392, 896316, 849882) | 884010.2 +/- 32539.2 (921347, 861697, 868987) | -33.1% |

## Reading

- A clean flush of one order costs about 3.7 ns more than at `7fbec32` (58.7 to 62.4 ns, +6.2%);
  at 100 and 1000 owners it is +3.0% and +3.4%, with the same sign in every `CascadePass` and
  `InitializedBag` row of up to 100 owners. Nothing is allocated. The pass itself is +1 to +2 ns
  (the N=100 row has one slow head launch). So fix round 3 did not move the clean flush: the
  interface cast it removed is on the dirty-check path, not on `Flush`, and the remaining few
  nanoseconds are in the flush outside the pass (not found).
- Earlier versions of the same change cost more: +9% to +10% (a guard phase walked on every flush),
  +4% to +6% (a record saved and restored around every owner), then +2% to +3% (a stale-guard step per
  tracker). Their tables are in `REPORT-r0` and `REPORT-r1`.
- A flush with a guard pays one `UPDATE` and one round trip by design (ADR-0024, Decision 7).

## Cloud re-measurement and fix (Issue #98, 2026-12-21)

After `c2fba4b` (v0.1.0-alpha.4, which implemented ADR-0024 and added/implemented ADR-0022 and
ADR-0026 through ADR-0033, plus ADR-0020 Amendment 4, ADR-0021, and ADR-0023 slice 2B), the clean
flush filter was re-measured against `7fbec32` using `scripts/run-benchmarks-cloud.sh --compare`
with three interleaved rounds per run (`base, head, head, base, base, head`) on `large` Linux x64
sandboxes (`8 vCPUs, 15 GiB`, AMD EPYC, Debian 13 trixie, .NET SDK `11.0.100`, runtime `10.0.16`,
BenchmarkDotNet `0.15.8`, `postgres:17-alpine` 2 CPUs / 2 GiB). Every benchmark row reported `0 B`
allocated in both the JSON (`BytesAllocatedPerOperation`) and CSV (`Allocated`) artifacts.

Filter:

```text
'*CascadePassBenchmarks.Flush' '*CascadePassBenchmarks.CascadePass' '*InitializedBagFlushBenchmarks*'
```

`global.json`, `CascadePassBenchmarks.cs`, and `InitializedBagFlushBenchmarks.cs` are unchanged
between `7fbec32` and `c2fba4b`/`c1ebd19`, and `Torpor.Benchmarks.csproj` keeps
`<TargetFramework>net10.0</TargetFramework>` (its only change since `7fbec32` adds
`<InterceptorsNamespaces>$(InterceptorsNamespaces);Torpor.Generated</InterceptorsNamespaces>` for
`ReadOnlyListBenchmarks`'s DTO projection).

### Table 3: before fix (`7fbec32` vs `c2fba4b`)

Sandbox `torpor-bench-20261221-162221-46288-12313`. Values are from `*-report-full.json` in ns;
P50 is the median of the three launches (all three listed), Mean is the mean +/- sample SD of the
three launch means.

| Benchmark | Params | Base P50 ns (r1, r2, r3) | Head P50 ns (r1, r2, r3) | P50 delta | Base Mean +/- SD ns | Head Mean +/- SD ns | Mean delta |
|---|---|---|---|---:|---:|---:|---:|
| CascadePassBenchmarks.Flush | Count=1 | 71.09 (71.68, 70.59, 71.09) | 84.13 (84.33, 81.43, 84.13) | +13.05 (+18.35%) | 71.12 +/- 0.55 | 83.36 +/- 1.65 | +12.23 (+17.20%) |
| CascadePassBenchmarks.CascadePass | Count=1 | 16.01 (16.02, 15.51, 16.01) | 17.79 (17.97, 17.79, 17.62) | +1.79 (+11.15%) | 15.83 +/- 0.28 | 17.82 +/- 0.21 | +1.99 (+12.54%) |
| CascadePassBenchmarks.Flush | Count=100 | 2069.30 (2085.76, 2060.30, 2069.30) | 2311.03 (2299.79, 2325.71, 2311.03) | +241.73 (+11.68%) | 2072.03 +/- 12.87 | 2311.75 +/- 12.88 | +239.72 (+11.57%) |
| CascadePassBenchmarks.CascadePass | Count=100 | 523.43 (532.20, 512.25, 523.43) | 605.40 (600.81, 605.40, 605.60) | +81.98 (+15.66%) | 522.59 +/- 9.81 | 602.97 +/- 2.99 | +80.38 (+15.38%) |
| CascadePassBenchmarks.Flush | Count=1000 | 21592.86 (23465.26, 21592.86, 20976.19) | 23393.28 (26089.82, 23393.28, 23033.70) | +1800.42 (+8.34%) | 22240.85 +/- 919.40 | 24264.55 +/- 1581.59 | +2023.70 (+9.10%) |
| CascadePassBenchmarks.CascadePass | Count=1000 | 6038.47 (6275.29, 6038.47, 5884.61) | 6343.00 (6343.00, 6307.92, 6855.52) | +304.53 (+5.04%) | 6131.62 +/- 215.78 | 6530.50 +/- 286.79 | +398.88 (+6.51%) |
| InitializedBagFlushBenchmarks.Flush | Count=1, M=10 | 197.42 (201.36, 195.05, 197.42) | 225.57 (225.57, 226.91, 225.14) | +28.15 (+14.26%) | 197.98 +/- 3.10 | 225.92 +/- 0.97 | +27.95 (+14.12%) |
| InitializedBagFlushBenchmarks.Flush | Count=1, M=100 | 977.39 (977.37, 978.42, 977.39) | 1073.47 (1039.86, 1089.01, 1073.47) | +96.08 (+9.83%) | 978.10 +/- 0.36 | 1067.64 +/- 25.35 | +89.54 (+9.15%) |
| InitializedBagFlushBenchmarks.Flush | Count=100, M=10 | 13526.11 (13559.51, 12942.64, 13526.11) | 13835.90 (14892.47, 13835.90, 13650.21) | +309.79 (+2.29%) | 13419.66 +/- 195.04 | 14100.19 +/- 622.88 | +680.53 (+5.07%) |
| InitializedBagFlushBenchmarks.Flush | Count=100, M=100 | 98118.47 (99149.43, 97972.40, 98118.47) | 106232.76 (111896.09, 105947.78, 106232.76) | +8114.28 (+8.27%) | 98462.65 +/- 680.82 | 108069.04 +/- 3316.90 | +9606.39 (+9.76%) |
| InitializedBagFlushBenchmarks.Flush | Count=1000, M=10 | 152540.68 (152540.68, 149815.89, 153650.51) | 160316.63 (169965.62, 159719.84, 160316.63) | +7775.95 (+5.10%) | 152331.41 +/- 1575.64 | 163476.85 +/- 5806.01 | +11145.44 (+7.32%) |
| InitializedBagFlushBenchmarks.Flush | Count=1000, M=100 | 1407373.18 (1274794.56, 1736102.35, 1407373.18) | 1558282.40 (2221283.53, 1390102.64, 1558282.40) | +150909.21 (+10.72%) | 1484000.47 +/- 235812.63 | 1750234.04 +/- 406917.33 | +266233.57 (+17.94%) |

At `c2fba4b` the regression was real and consistent across all three rounds, not noise: +13.05 ns
(+18.35%) on `Flush/1`, +1.79 ns (+11.15%) on `CascadePass/1`, and +96.08 ns (+9.83%) on
`InitializedBagFlushBenchmarks.Flush` with 1 owner and 100 members. `TPersistence.Changes` for
`Order` and `OrderLine` was unchanged from `7fbec32`; the cost sat in the session flush, cascade
pass, and update scan loops:

- `Session.Flush` and `Session.FlushAsync` always called `_implicitTransaction.Commit[Async]()` and
  `AcceptWrites()` even when `WriteAll` returned `false`, paying a second `_walkingEntries`
  try/finally, a second `_cascade?.Accepted()`, `_trackers.AcceptWrites(_queuedRows)`, and
  `_trackers.CompactSparse()` on every clean flush.
- `EntityTracker.NextWrite` and `HasWrite` ran a four-arm `switch (kind)` and re-checked
  `_entries.ReadOnlyCount != 0` inside the per-entry loop on every loaded `Order` and `OrderLine`.
- `EntityTracker.CascadeCollections(CollectionCascadePass)` called `LoadedMode(index)` (re-reading
  `ReadOnlyCount`) per loaded owner.
- `CollectionField.Classify` tested `CascadeMode.ReadOnly` before `CascadeMode.Loaded`,
  `CollectionCascadePass.Visit` called `SettlePendingOfReadOnlyOwner` on `Loaded` untouched bags,
  and `CollectionCascadePass.VerifyThenMakeGuardsDue` wrapped `_trackers.VerifyOwnerLinks()` in a
  `try/catch` even when `_recordedOwners` was `false`.

### Fix in `c1ebd19`

1. `Session.Flush` and `Session.FlushAsync` call `_implicitTransaction.Commit[Async]()` and
   `AcceptWrites()` only when `WriteAll[Async]` returns `true` (matching ADR-0031 Decision 6, which
   compacts on `Evict` and on a flush that accepted writes).
2. `EntityTracker.NextWrite` and `HasWrite` route `WriteKind.Update` directly to `FindUpdate` /
   `NextUpdate`, which hoist `_entries.ReadOnlyCount == 0` into a dedicated loop without per-entry
   `switch (kind)`, `ReadOnlyCount` reloads, or `out write` assignments on clean loaded entries.
3. `EntityTracker.CascadeCollections(CollectionCascadePass)` hoists `hasReadOnly` outside the loop.
4. `CollectionField.Classify` checks `CascadeMode.Loaded` before `CascadeMode.ReadOnly`,
   `CollectionCascadePass.Visit` guards `SettlePendingOfReadOnlyOwner` with
   `visit.Mode == CascadeMode.ReadOnly`, and `VerifyThenMakeGuardsDue` calls
   `_trackers.VerifyOwnerLinks()` directly when `!_recordedOwners`.

### Table 4: after fix (`7fbec32` vs `c1ebd19`)

Sandbox `torpor-bench-20261221-170549-50594-7659`. Same hardware class, runtime, filter, and JSON
measurement rules as Table 3 (`0 B` allocated in every row in both JSON and CSV).

| Benchmark | Params | Base P50 ns (r1, r2, r3) | Head P50 ns (r1, r2, r3) | P50 delta | Base Mean +/- SD ns | Head Mean +/- SD ns | Mean delta |
|---|---|---|---|---:|---:|---:|---:|
| CascadePassBenchmarks.Flush | Count=1 | 71.82 (69.15, 81.66, 71.82) | 71.02 (72.02, 70.87, 71.02) | -0.80 (-1.12%) | 74.23 +/- 6.56 | 71.37 +/- 0.56 | -2.85 (-3.85%) |
| CascadePassBenchmarks.CascadePass | Count=1 | 15.90 (15.90, 15.53, 16.00) | 17.57 (17.57, 17.54, 17.90) | +1.67 (+10.53%) | 15.81 +/- 0.25 | 17.69 +/- 0.18 | +1.88 (+11.91%) |
| CascadePassBenchmarks.Flush | Count=100 | 2065.18 (2053.90, 2065.18, 2065.18) | 1982.10 (2115.76, 1940.62, 1982.10) | -83.08 (-4.02%) | 2062.10 +/- 6.94 | 2012.91 +/- 91.49 | -49.19 (-2.39%) |
| CascadePassBenchmarks.CascadePass | Count=100 | 523.83 (524.05, 516.40, 523.83) | 572.00 (566.09, 572.75, 572.00) | +48.17 (+9.20%) | 521.43 +/- 4.53 | 570.47 +/- 3.60 | +49.04 (+9.41%) |
| CascadePassBenchmarks.Flush | Count=1000 | 21788.14 (21788.14, 22132.99, 21425.32) | 20570.77 (20758.67, 20570.77, 20110.65) | -1217.37 (-5.59%) | 21859.34 +/- 362.54 | 20762.03 +/- 196.66 | -1097.31 (-5.02%) |
| CascadePassBenchmarks.CascadePass | Count=1000 | 6336.97 (6336.97, 6020.09, 6347.06) | 6371.97 (6371.97, 6755.18, 6325.44) | +35.00 (+0.55%) | 6267.27 +/- 196.03 | 6488.15 +/- 230.86 | +220.88 (+3.52%) |
| InitializedBagFlushBenchmarks.Flush | Count=1, M=10 | 199.56 (199.52, 199.56, 201.95) | 173.68 (169.27, 173.68, 178.71) | -25.87 (-12.97%) | 200.41 +/- 1.45 | 174.16 +/- 4.69 | -26.25 (-13.10%) |
| InitializedBagFlushBenchmarks.Flush | Count=1, M=100 | 983.65 (983.65, 990.26, 975.80) | 617.49 (637.58, 617.49, 614.15) | -366.16 (-37.22%) | 983.89 +/- 7.46 | 623.70 +/- 12.56 | -360.19 (-36.61%) |
| InitializedBagFlushBenchmarks.Flush | Count=100, M=10 | 13224.48 (14551.02, 12986.49, 13224.48) | 9912.70 (10159.91, 9912.70, 9871.83) | -3311.78 (-25.04%) | 13636.03 +/- 853.12 | 10055.16 +/- 229.79 | -3580.87 (-26.26%) |
| InitializedBagFlushBenchmarks.Flush | Count=100, M=100 | 98258.98 (98122.18, 98258.98, 99148.61) | 68546.74 (68546.74, 68092.57, 72341.62) | -29712.24 (-30.24%) | 98491.25 +/- 265.90 | 69673.79 +/- 2250.77 | -28817.46 (-29.26%) |
| InitializedBagFlushBenchmarks.Flush | Count=1000, M=10 | 150677.94 (154608.46, 150676.76, 150677.94) | 122041.94 (120816.18, 125370.63, 122041.94) | -28636.01 (-19.00%) | 151911.90 +/- 2131.53 | 122468.56 +/- 2566.40 | -29443.34 (-19.38%) |
| InitializedBagFlushBenchmarks.Flush | Count=1000, M=100 | 1381697.86 (1123428.16, 1410061.16, 1381697.86) | 1036600.41 (1036600.41, 1013659.47, 1128127.41) | -345097.45 (-24.98%) | 1309290.10 +/- 159707.73 | 1072156.85 +/- 75477.76 | -237133.24 (-18.11%) |

Note: `scripts/compare-benchmarks.sh` parses BenchmarkDotNet's already-rounded
`*-report-github.md` P50 values before computing percentages (for example, `71.82` and `71.02 ns`
for `Flush/1` print `-1.11%` there versus `-1.12%` from raw JSON above) and formats displayed P50
columns to 4 significant digits (`%.4g`).

### Cost decomposition (P50 medians)

| Run | Side | Flush - CascadePass (Count=1) | CascadePass / owner (1..100) | Dirty check / owner (1..100) | Bag / member (Count=1, M=10..100) |
|---|---|---:|---:|---:|---:|
| Table 3 | base (`7fbec32`) | 55.08 ns | 5.13 ns | 15.06 ns | 8.67 ns |
| Table 3 | head (`c2fba4b`) | 66.34 ns | 5.94 ns | 16.56 ns | 9.42 ns |
| Table 3 | delta | +11.26 ns | +0.81 ns | +1.50 ns | +0.75 ns |
| Table 4 | base (`7fbec32`) | 55.92 ns | 5.13 ns | 15.00 ns | 8.71 ns |
| Table 4 | head (`c1ebd19`) | 53.44 ns | 5.60 ns | 13.70 ns | 4.93 ns |
| Table 4 | delta | -2.48 ns | +0.47 ns | -1.30 ns | -3.78 ns |

### Reading after `c1ebd19`

- Every `Flush` row is now faster than `7fbec32` (by -1.12% to -37.22% P50, and -2.39% to -36.61%
  Mean). The `OrderLine` dirty-check loop dropped from 8.71 to 4.93 ns per member (-3.78 ns/member),
  driving the -12.97% to -37.22% gains across `InitializedBagFlushBenchmarks`.
- Across the two separate sandboxes (indicative only; `7fbec32` bases agreed within ~1% on these
  two rows, and within 4.94% across all 12), `c1ebd19` vs `c2fba4b` reduced `Flush/1` from 84.13 to
  71.02 ns (-15.59%) and `InitializedBagFlushBenchmarks.Flush/1/100` from 1073.47 to 617.49 ns
  (-42.48%).
- `CascadePass` alone retains +1.67 ns at `Count=1` (+10.53%) and +48.17 ns at `Count=100`
  (+9.20%, down from +81.98 ns at `c2fba4b`; +0.55% at `Count=1000`), reflecting the remaining
  per-flush `_recordedOwners` checks and read-only support; the savings outside the pass more than
  offset it on every full flush.
- Verification on `c1ebd19`: `scripts/test-cloud.sh --no-aot` passed in sandbox
  `torpor-test-20261221-170544-49698-7929` (`Torpor.Tests` 3,290/3,290 on net10/net11,
  `Torpor.Allocations.Tests` 36/36 on net10/net11, `Torpor.Npgsql.IntegrationTests` 806/806,
  `Torpor.Samples.Tests` 1,659/1,659, `Torpor.Generators.Tests` 1,324/1,324,
  `Torpor.Reference.NHibernate` 146/146, `Torpor.Hosting.Tests` 124/124 on net10/net11,
  `Torpor.Spikes.AotAccess` 21/21, `Torpor.Npgsql.AotTests` 8 passed / 750 skipped without AOT).
- A follow-up commit (`5db78aa`) restored re-entrant `SetReadOnly` safety during `FindUpdate` and
  `CascadeCollections` (checking `ReadOnlyCount != 0` per entry and falling back only if it
  transitions `0 -> >0`; not re-benchmarked) and added sparse compaction for cancelled adds in
  `Session.Delete` (outside an entry walk or statement).
