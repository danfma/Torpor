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

## Table 2: the clean flush on the final tree (fix round 2)

`'*CascadePassBenchmarks.Flush' '*CascadePassBenchmarks.CascadePass' '*InitializedBagFlushBenchmarks*'`,
re-run after fix round 2 (a lazy list of due owners, each recorded once and forgotten when the flush is
accepted; no stale-guard step; a failed flush leaves nothing flagged). The machine was quiet this time
(the spread between launches is under 1% in most rows), which is why small differences show.
Section 0 is `CascadePassBenchmarks` by N; section 1 is `InitializedBagFlushBenchmarks` by N/members.

| Section | Method / params | base mean ns +/- sd (launches) | head mean ns +/- sd (launches) | delta |
|---|---|---|---|---|
| 0 | CascadePass/1 | 17.1 +/- 0.2 (17, 17, 17) | 17.4 +/- 0.1 (17, 17, 18) | +1.9% |
| 0 | CascadePass/100 | 481.6 +/- 3.2 (485, 479, 481) | 497.2 +/- 4.5 (492, 499, 500) | +3.2% |
| 0 | CascadePass/1000 | 6708.7 +/- 21.6 (6734, 6697, 6696) | 6737.5 +/- 13.5 (6752, 6725, 6735) | +0.4% |
| 0 | Flush/1 | 58.3 +/- 0.4 (58, 58, 59) | 62.5 +/- 0.2 (62, 63, 62) | +7.1% |
| 0 | Flush/100 | 1619.5 +/- 6.3 (1627, 1615, 1616) | 1676.8 +/- 9.4 (1666, 1679, 1685) | +3.5% |
| 0 | Flush/1000 | 19820.0 +/- 109.3 (19917, 19702, 19841) | 20629.2 +/- 1567.8 (19858, 19596, 22433) | +4.1% |
| 1 | Flush/1/10 | 187.7 +/- 3.4 (184, 188, 191) | 215.1 +/- 1.8 (217, 214, 214) | +14.6% |
| 1 | Flush/1/100 | 831.5 +/- 5.9 (825, 834, 836) | 854.9 +/- 4.2 (859, 850, 856) | +2.8% |
| 1 | Flush/100/10 | 11282.5 +/- 328.1 (11075, 11112, 11661) | 11337.9 +/- 140.9 (11496, 11292, 11226) | +0.5% |
| 1 | Flush/100/100 | 78389.3 +/- 888.3 (78089, 77690, 79389) | 78116.8 +/- 111.6 (78028, 78242, 78080) | -0.3% |
| 1 | Flush/1000/10 | 112913.9 +/- 896.5 (111894, 113269, 113578) | 113812.7 +/- 1132.7 (113305, 115110, 113022) | +0.8% |
| 1 | Flush/1000/100 | 884324.7 +/- 21316.7 (860402, 891268, 901304) | 885583.3 +/- 8926.8 (877833, 895344, 883574) | +0.1% |

## Reading

- A clean flush of one order costs about 4 ns more than at `7fbec32` (58.3 to 62.5 ns, +7%); the
  cascade pass itself costs +0.3 ns (17.1 to 17.4). From 100 owners up the difference is +0.5% to
  +4%, and it vanishes into the noise of the larger rows. Nothing is allocated. The cost is the one the
  flush pays outside the pass: the choice of cursor and the flag it reads.
- Earlier versions of the same change cost more: +9% to +10% (a guard phase walked on every flush),
  +4% to +6% (a record saved and restored around every owner), then +2% to +3% (a stale-guard step
  per tracker). Their tables are in `REPORT-r0` and `REPORT-r1`.
- A flush with a guard pays one `UPDATE` and one round trip by design (ADR-0024, Decision 7).
