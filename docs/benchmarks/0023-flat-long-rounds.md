# Benchmark 0023: rounds of the longer flat comparison (#93)

Generated from the BenchmarkDotNet reports of each round. Base and control are two builds of
`e783039d`, head is `0ed9d8b1`. A row is called slower or faster when the difference of the
median P50s is larger than the control's and every round has the same sign. The head was built with
the base's benchmarks. The control ran in read rounds 1 to 4, and its difference is against the base
of those rounds. The write half and a second clean flush were measured later, on another VM of the
same shape, with the control in every round. The summaries of these tables are in
[benchmark 0023](0023-table-per-hierarchy.md#the-read-half-again-with-a-noise-control).

## Read half

| Row | Rounds | Base P50 | Head P50 | Difference | Per round | Control (rounds) | Control per round | Verdict |
|---|---:|---:|---:|---:|---:|---:|---:|---|
| ChildrenOfOneBenchmarks.Torpor Children=10 | 6 | 351.9 μs | 355.8 μs | +1.08% | -5.05% to +46.00% | -0.34% (4) | -6.44% to +6.75% | not distinguishable |
| ChildrenOfOneBenchmarks.Torpor Children=100 | 6 | 361.9 μs | 359.7 μs | -0.61% | -6.85% to +1.95% | -2.85% (4) | -7.27% to +2.99% | not distinguishable |
| ChildrenOfOneBenchmarks.TorporFetch Children=10 | 6 | 380.6 μs | 372.9 μs | -2.00% | -4.26% to +3.88% | -2.52% (4) | -4.51% to +3.88% | not distinguishable |
| ChildrenOfOneBenchmarks.TorporFetch Children=100 | 6 | 377.4 μs | 362.4 μs | -3.99% | -16.16% to +4.04% | -4.23% (4) | -8.74% to +0.59% | not distinguishable |
| GetByIdBenchmarks.Torpor | 6 | 186.2 μs | 185.3 μs | -0.48% | -3.60% to +1.75% | -0.32% (4) | -3.86% to +2.33% | not distinguishable |
| HydrationBenchmarks.Torpor | 6 | 56.28 ns | 55.66 ns | -1.11% | -10.68% to +10.32% | +0.59% (4) | -9.60% to +7.49% | not distinguishable |
| HydrationBenchmarks.TorporThroughTracker | 6 | 63.25 ns | 62.45 ns | -1.26% | -14.66% to +0.83% | -0.62% (4) | -3.40% to +0.66% | not distinguishable |
| LoadManyByIdBenchmarks.Torpor Count=10 | 6 | 1.339 ms | 1.302 ms | -2.80% | -4.63% to -0.44% | -3.68% (4) | -7.23% to -0.66% | not distinguishable |
| StatelessListBenchmarks.Dto Count=1000 | 6 | 1.383 ms | 1.363 ms | -1.41% | -14.74% to +2.87% | -1.46% (4) | -4.90% to +1.62% | not distinguishable |
| StatelessListBenchmarks.ReadOnly Count=1000 | 6 | 2.175 ms | 2.17 ms | -0.23% | -1.73% to +4.27% | +1.37% (4) | -1.03% to +3.66% | not distinguishable |
| StatelessListBenchmarks.Stateless Count=1000 | 6 | 2.005 ms | 1.999 ms | -0.27% | -3.19% to +4.54% | +1.37% (4) | -1.75% to +2.79% | not distinguishable |
| StatelessListBenchmarks.Tracked Count=1000 | 6 | 2.557 ms | 2.517 ms | -1.55% | -3.04% to +1.96% | -1.42% (4) | -4.77% to +2.26% | not distinguishable |

P50 of each round:

| Row | Side | R1 | R2 | R3 | R4 | R5 | R6 | Allocated |
|---|---|---:|---:|---:|---:|---:|---:|---:|
| ChildrenOfOneBenchmarks.Torpor Children=10 | base | 354.1 μs | 352.8 μs | 374.3 μs | 350.6 μs | 351.1 μs | 338.9 μs | 11.95 KB, 11.96 KB |
| ChildrenOfOneBenchmarks.Torpor Children=10 | head | 517 μs | 372.6 μs | 355.4 μs | 337.1 μs | 356.1 μs | 340.3 μs | 11.93 KB, 11.96 KB, 11.97 KB |
| ChildrenOfOneBenchmarks.Torpor Children=10 | ctrl | 354.3 μs | 376.6 μs | 350.2 μs | 346.5 μs | - | - | 11.94 KB, 11.95 KB |
| ChildrenOfOneBenchmarks.Torpor Children=100 | base | 359 μs | 381 μs | 364.8 μs | 358 μs | 368.1 μs | 341.2 μs | 46.05 KB |
| ChildrenOfOneBenchmarks.Torpor Children=100 | head | 366 μs | 354.9 μs | 370.1 μs | 343 μs | 364.5 μs | 347.4 μs | 46.05 KB, 46.06 KB, 46.07 KB |
| ChildrenOfOneBenchmarks.Torpor Children=100 | ctrl | 340.4 μs | 353.3 μs | 349.9 μs | 368.7 μs | - | - | 46.04 KB, 46.05 KB |
| ChildrenOfOneBenchmarks.TorporFetch Children=10 | base | 381.6 μs | 379.5 μs | 387.6 μs | 357.9 μs | 388.7 μs | 352.5 μs | 13.65 KB, 13.66 KB |
| ChildrenOfOneBenchmarks.TorporFetch Children=10 | head | 374.1 μs | 382.4 μs | 371.1 μs | 371.8 μs | 381.2 μs | 356.5 μs | 13.68 KB, 13.69 KB |
| ChildrenOfOneBenchmarks.TorporFetch Children=10 | ctrl | 368.3 μs | 386.5 μs | 370.1 μs | 371.8 μs | - | - | 13.65 KB, 13.66 KB |
| ChildrenOfOneBenchmarks.TorporFetch Children=100 | base | 358.5 μs | 373.1 μs | 381.7 μs | 399.2 μs | 392.7 μs | 354.3 μs | 47.76 KB, 47.77 KB |
| ChildrenOfOneBenchmarks.TorporFetch Children=100 | head | 360.3 μs | 379.6 μs | 364.4 μs | 334.7 μs | 352.3 μs | 368.6 μs | 47.79 KB, 47.8 KB |
| ChildrenOfOneBenchmarks.TorporFetch Children=100 | ctrl | 358.6 μs | 375.3 μs | 352.3 μs | 364.3 μs | - | - | 47.77 KB |
| GetByIdBenchmarks.Torpor | base | 184.9 μs | 193.2 μs | 185.8 μs | 186.7 μs | 183 μs | 191.7 μs | 5.08 KB, 5.09 KB, 5.1 KB |
| GetByIdBenchmarks.Torpor | head | 185.9 μs | 189 μs | 182.9 μs | 184.6 μs | 186.2 μs | 184.8 μs | 5.1 KB, 5.11 KB |
| GetByIdBenchmarks.Torpor | ctrl | 189.2 μs | 188.7 μs | 182.6 μs | 179.5 μs | - | - | 5.09 KB, 5.1 KB |
| HydrationBenchmarks.Torpor | base | 55.23 ns | 56.47 ns | 60.74 ns | 54.97 ns | 59.25 ns | 56.1 ns | 176 B |
| HydrationBenchmarks.Torpor | head | 60.93 ns | 56.94 ns | 54.25 ns | 52.7 ns | 54.38 ns | 56.98 ns | 176 B |
| HydrationBenchmarks.Torpor | ctrl | 56.62 ns | 55.74 ns | 54.91 ns | 59.09 ns | - | - | 176 B |
| HydrationBenchmarks.TorporThroughTracker | base | 63.19 ns | 63.67 ns | 63.31 ns | 62.85 ns | 62.93 ns | 71.69 ns | 176 B |
| HydrationBenchmarks.TorporThroughTracker | head | 63.22 ns | 64.2 ns | 60.32 ns | 62.16 ns | 62.75 ns | 61.18 ns | 176 B |
| HydrationBenchmarks.TorporThroughTracker | ctrl | 63.61 ns | 63.22 ns | 61.16 ns | 62.49 ns | - | - | 176 B |
| LoadManyByIdBenchmarks.Torpor Count=10 | base | 1.36 ms | 1.37 ms | 1.355 ms | 1.304 ms | 1.324 ms | 1.303 ms | 25.17 KB, 25.18 KB, 25.19 KB |
| LoadManyByIdBenchmarks.Torpor Count=10 | head | 1.297 ms | 1.364 ms | 1.332 ms | 1.268 ms | 1.307 ms | 1.296 ms | 25.18 KB, 25.19 KB, 25.2 KB |
| LoadManyByIdBenchmarks.Torpor Count=10 | ctrl | 1.336 ms | 1.361 ms | 1.257 ms | 1.279 ms | - | - | 25.18 KB, 25.19 KB |
| StatelessListBenchmarks.Dto Count=1000 | base | 1.359 ms | 1.376 ms | 1.371 ms | 1.389 ms | 1.394 ms | 1.56 ms | 207.3 KB, 207.32 KB, 207.37 KB, 207.38 KB |
| StatelessListBenchmarks.Dto Count=1000 | head | 1.398 ms | 1.373 ms | 1.316 ms | 1.355 ms | 1.371 ms | 1.33 ms | 207.32 KB, 207.33 KB, 207.37 KB |
| StatelessListBenchmarks.Dto Count=1000 | ctrl | 1.381 ms | 1.37 ms | 1.337 ms | 1.321 ms | - | - | 207.31 KB, 207.32 KB, 207.33 KB, 207.35 KB |
| StatelessListBenchmarks.ReadOnly Count=1000 | base | 2.189 ms | 2.224 ms | 2.196 ms | 2.158 ms | 2.161 ms | 2.144 ms | 941.35 KB, 941.36 KB, 941.39 KB, 941.4 KB |
| StatelessListBenchmarks.ReadOnly Count=1000 | head | 2.23 ms | 2.319 ms | 2.158 ms | 2.162 ms | 2.178 ms | 2.158 ms | 941.33 KB, 941.37 KB, 941.38 KB, 941.45 KB |
| StatelessListBenchmarks.ReadOnly Count=1000 | ctrl | 2.219 ms | 2.201 ms | 2.226 ms | 2.237 ms | - | - | 941.36 KB, 941.37 KB |
| StatelessListBenchmarks.Stateless Count=1000 | base | 2.005 ms | 2.004 ms | 2.005 ms | 1.984 ms | 2.025 ms | 1.993 ms | 727.02 KB, 727.03 KB, 727.04 KB, 727.07 KB |
| StatelessListBenchmarks.Stateless Count=1000 | head | 2.053 ms | 2.095 ms | 1.941 ms | 2.001 ms | 1.997 ms | 1.932 ms | 727.08 KB, 727.1 KB, 727.12 KB, 727.13 KB, 727.15 KB |
| StatelessListBenchmarks.Stateless Count=1000 | ctrl | 2.061 ms | 2.037 ms | 1.97 ms | 2.027 ms | - | - | 727.02 KB, 727.03 KB, 727.05 KB, 727.08 KB |
| StatelessListBenchmarks.Tracked Count=1000 | base | 2.605 ms | 2.65 ms | 2.6 ms | 2.476 ms | 2.472 ms | 2.513 ms | 1050.53 KB, 1050.54 KB, 1050.55 KB |
| StatelessListBenchmarks.Tracked Count=1000 | head | 2.563 ms | 2.702 ms | 2.521 ms | 2.501 ms | 2.513 ms | 2.473 ms | 1050.56 KB, 1050.57 KB, 1050.58 KB |
| StatelessListBenchmarks.Tracked Count=1000 | ctrl | 2.599 ms | 2.659 ms | 2.476 ms | 2.532 ms | - | - | 1050.54 KB, 1050.55 KB |

## Clean flush

| Row | Rounds | Base P50 | Head P50 | Difference | Per round | Control (rounds) | Control per round | Verdict |
|---|---:|---:|---:|---:|---:|---:|---:|---|
| CleanFlushBenchmarks.TorporFlush | 2 | 73.9 ns | 80.51 ns | +8.94% | +8.78% to +9.11% | +2.03% (2) | +0.19% to +3.89% | slower |

P50 of each round:

| Row | Side | R1 | R2 | Allocated |
|---|---|---:|---:|---:|
| CleanFlushBenchmarks.TorporFlush | base | 74.32 ns | 73.48 ns | - |
| CleanFlushBenchmarks.TorporFlush | head | 81.09 ns | 79.93 ns | - |
| CleanFlushBenchmarks.TorporFlush | ctrl | 74.46 ns | 76.34 ns | - |

## Write half

8 rounds, with the control in every one. A verdict follows the rule above.

| Row | Rounds | Base P50 | Head P50 | Difference | Per round | Control (rounds) | Control per round | Allocated base / head / control | Verdict |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| InsertManyBenchmarks.Torpor Count=10 | 8 | 533.6 μs | 533 μs | -0.12% | -15.02% to +24.06% | +5.00% (8) | -18.31% to +36.94% | 33.19 KB to 33.31 KB / 33.15 KB to 33.31 KB / 33.27 KB to 33.30 KB | not distinguishable |
| InsertManyBenchmarks.Torpor Count=100 | 8 | 2.737 ms | 2.729 ms | -0.28% | -8.17% to +10.87% | +1.70% (8) | -10.44% to +16.10% | 293.59 KB to 293.63 KB / 293.59 KB to 293.64 KB / 293.60 KB to 293.66 KB | not distinguishable |
| LoadModifyFlushBenchmarks.Torpor | 8 | 421.5 μs | 425.2 μs | +0.87% | -22.56% to +56.02% | +12.18% (8) | -13.51% to +47.26% | 7.26 KB to 7.29 KB / 7.26 KB to 7.30 KB / 7.26 KB to 7.30 KB | not distinguishable |
| UpdateManyBenchmarks.Torpor Count=10 | 8 | 2.065 ms | 2.083 ms | +0.83% | -27.68% to +20.79% | -3.67% (8) | -29.79% to +35.58% | 38.33 KB to 38.36 KB / 38.34 KB to 38.37 KB / 38.33 KB to 38.35 KB | not distinguishable |
| UpdateManyBenchmarks.Torpor Count=100 | 8 | 16.62 ms | 16.29 ms | -1.98% | -14.62% to +15.82% | -1.84% (8) | -11.39% to +20.54% | 333.15 KB to 333.23 KB / 333.18 KB to 333.25 KB / 333.16 KB to 333.21 KB | not distinguishable |

P50 of each round:

| Row | Side | R1 | R2 | R3 | R4 | R5 | R6 | R7 | R8 | Allocated |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| InsertManyBenchmarks.Torpor Count=10 | base | 503.2 μs | 536.9 μs | 529.4 μs | 530.4 μs | 651.2 μs | 503.6 μs | 557.7 μs | 628.1 μs | 33.19 KB, 33.24 KB, 33.27 KB, 33.29 KB, 33.30 KB, 33.31 KB |
| InsertManyBenchmarks.Torpor Count=10 | head | 521.9 μs | 532.2 μs | 530 μs | 552.8 μs | 707.4 μs | 624.8 μs | 525.3 μs | 533.8 μs | 33.15 KB, 33.23 KB, 33.25 KB, 33.28 KB, 33.29 KB, 33.30 KB, 33.31 KB |
| InsertManyBenchmarks.Torpor Count=10 | ctrl | 560.7 μs | 604.6 μs | 506.2 μs | 643.4 μs | 559.9 μs | 689.7 μs | 494.9 μs | 513.1 μs | 33.27 KB, 33.28 KB, 33.29 KB, 33.30 KB |
| InsertManyBenchmarks.Torpor Count=100 | base | 2.664 ms | 2.769 ms | 2.714 ms | 2.711 ms | 2.989 ms | 2.694 ms | 2.76 ms | 2.942 ms | 293.59 KB, 293.61 KB, 293.62 KB, 293.63 KB |
| InsertManyBenchmarks.Torpor Count=100 | head | 2.697 ms | 2.624 ms | 2.649 ms | 2.757 ms | 2.815 ms | 2.987 ms | 2.774 ms | 2.701 ms | 293.59 KB, 293.61 KB, 293.62 KB, 293.63 KB, 293.64 KB |
| InsertManyBenchmarks.Torpor Count=100 | ctrl | 2.808 ms | 2.917 ms | 2.664 ms | 2.891 ms | 2.759 ms | 3.128 ms | 2.691 ms | 2.635 ms | 293.60 KB, 293.61 KB, 293.62 KB, 293.64 KB, 293.65 KB, 293.66 KB |
| LoadModifyFlushBenchmarks.Torpor | base | 471.9 μs | 428.3 μs | 415.1 μs | 401.5 μs | 418.3 μs | 419.4 μs | 423.6 μs | 520 μs | 7.26 KB, 7.27 KB, 7.28 KB, 7.29 KB |
| LoadModifyFlushBenchmarks.Torpor | head | 416.5 μs | 422.7 μs | 406.7 μs | 626.5 μs | 451.3 μs | 436.5 μs | 427.7 μs | 402.7 μs | 7.26 KB, 7.28 KB, 7.29 KB, 7.30 KB |
| LoadModifyFlushBenchmarks.Torpor | ctrl | 408.2 μs | 553.1 μs | 404 μs | 577.1 μs | 446.8 μs | 617.6 μs | 440.6 μs | 498.8 μs | 7.26 KB, 7.27 KB, 7.28 KB, 7.29 KB, 7.30 KB |
| UpdateManyBenchmarks.Torpor Count=10 | base | 2.854 ms | 2.121 ms | 2.02 ms | 1.984 ms | 2.111 ms | 1.967 ms | 2.007 ms | 2.445 ms | 38.33 KB, 38.34 KB, 38.35 KB, 38.36 KB |
| UpdateManyBenchmarks.Torpor Count=10 | head | 2.064 ms | 2.144 ms | 1.977 ms | 2.041 ms | 2.101 ms | 2.377 ms | 2.149 ms | 1.962 ms | 38.34 KB, 38.35 KB, 38.36 KB, 38.37 KB |
| UpdateManyBenchmarks.Torpor Count=10 | ctrl | 2.004 ms | 1.968 ms | 1.969 ms | 1.974 ms | 2.061 ms | 2.667 ms | 1.976 ms | 2.417 ms | 38.33 KB, 38.34 KB, 38.35 KB |
| UpdateManyBenchmarks.Torpor Count=100 | base | 18.57 ms | 17.09 ms | 15.86 ms | 15.69 ms | 16.15 ms | 18.95 ms | 15.72 ms | 18.47 ms | 333.15 KB, 333.18 KB, 333.21 KB, 333.22 KB, 333.23 KB |
| UpdateManyBenchmarks.Torpor Count=100 | head | 17.75 ms | 17.72 ms | 15.83 ms | 15.84 ms | 16.4 ms | 16.19 ms | 18.2 ms | 15.77 ms | 333.18 KB, 333.19 KB, 333.21 KB, 333.23 KB, 333.24 KB, 333.25 KB |
| UpdateManyBenchmarks.Torpor Count=100 | ctrl | 16.45 ms | 15.63 ms | 16.18 ms | 18.91 ms | 15.71 ms | 20.85 ms | 15.48 ms | 18.67 ms | 333.16 KB, 333.17 KB, 333.18 KB, 333.19 KB, 333.20 KB, 333.21 KB |

## Clean flush, 4 rounds

Measured with the write half; not pooled with the 2 rounds above.

| Row | Rounds | Base P50 | Head P50 | Difference | Per round | Control (rounds) | Control per round | Allocated base / head / control | Verdict |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| CleanFlushBenchmarks.TorporFlush | 4 | 74.1 ns | 81.73 ns | +10.29% | +5.02% to +15.90% | +1.39% (4) | -3.29% to +2.05% | 0 B / 0 B / 0 B | slower |

P50 of each round:

| Row | Side | R1 | R2 | R3 | R4 | Allocated |
|---|---|---:|---:|---:|---:|---:|
| CleanFlushBenchmarks.TorporFlush | base | 74.49 ns | 73.66 ns | 75.95 ns | 73.72 ns | 0 B |
| CleanFlushBenchmarks.TorporFlush | head | 81.35 ns | 82.1 ns | 79.77 ns | 85.44 ns | 0 B |
| CleanFlushBenchmarks.TorporFlush | ctrl | 75.28 ns | 75.17 ns | 73.45 ns | 75.1 ns | 0 B |
