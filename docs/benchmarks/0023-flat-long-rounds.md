# Benchmark 0023: rounds of the longer flat comparison (#93)

Generated from the BenchmarkDotNet reports of each round. Base and control are two builds of
`e783039d`, head is `0ed9d8b1`. A row is called slower or faster when the difference of the
median P50s is larger than the control's and every round has the same sign.

## Read half

| Row | Rounds | Base P50 | Head P50 | Difference | Per round | Control (rounds) | Control per round | Verdict |
|---|---:|---:|---:|---:|---:|---:|---:|---|
| ChildrenOfOneBenchmarks.Torpor Children=10 | 2 | 353.4 μs | 444.8 μs | +25.85% | +5.61% to +46.00% | +3.40% (2) | +0.06% to +6.75% | slower |
| ChildrenOfOneBenchmarks.Torpor Children=100 | 2 | 370 μs | 360.4 μs | -2.58% | -6.85% to +1.95% | -6.26% (2) | -7.27% to -5.18% | not distinguishable |
| ChildrenOfOneBenchmarks.TorporFetch Children=10 | 2 | 380.6 μs | 378.2 μs | -0.60% | -1.97% to +0.76% | -0.83% (2) | -3.49% to +1.84% | not distinguishable |
| ChildrenOfOneBenchmarks.TorporFetch Children=100 | 2 | 365.8 μs | 369.9 μs | +1.13% | +0.50% to +1.74% | +0.31% (2) | +0.03% to +0.59% | slower |
| GetByIdBenchmarks.Torpor | 2 | 189.1 μs | 187.4 μs | -0.85% | -2.17% to +0.54% | -0.05% (2) | -2.33% to +2.33% | not distinguishable |
| HydrationBenchmarks.Torpor | 2 | 55.85 ns | 58.94 ns | +5.52% | +0.83% to +10.32% | +0.59% (2) | -1.29% to +2.52% | slower |
| HydrationBenchmarks.TorporThroughTracker | 2 | 63.43 ns | 63.71 ns | +0.44% | +0.05% to +0.83% | -0.02% (2) | -0.71% to +0.66% | slower |
| LoadManyByIdBenchmarks.Torpor Count=10 | 2 | 1.365 ms | 1.331 ms | -2.53% | -4.63% to -0.44% | -1.21% (2) | -1.76% to -0.66% | faster |
| StatelessListBenchmarks.Dto Count=1000 | 2 | 1.367 ms | 1.385 ms | +1.32% | -0.22% to +2.87% | +0.59% (2) | -0.44% to +1.62% | not distinguishable |
| StatelessListBenchmarks.ReadOnly Count=1000 | 2 | 2.207 ms | 2.275 ms | +3.08% | +1.87% to +4.27% | +0.16% (2) | -1.03% to +1.37% | slower |
| StatelessListBenchmarks.Stateless Count=1000 | 2 | 2.005 ms | 2.074 ms | +3.47% | +2.39% to +4.54% | +2.22% (2) | +1.65% to +2.79% | slower |
| StatelessListBenchmarks.Tracked Count=1000 | 2 | 2.627 ms | 2.632 ms | +0.19% | -1.61% to +1.96% | +0.06% (2) | -0.23% to +0.34% | not distinguishable |

P50 of each round:

| Row | Side | R1 | R2 | Allocated |
|---|---|---:|---:|---:|
| ChildrenOfOneBenchmarks.Torpor Children=10 | base | 354.1 μs | 352.8 μs | 11.95 KB, 11.96 KB |
| ChildrenOfOneBenchmarks.Torpor Children=10 | head | 517 μs | 372.6 μs | 11.93 KB, 11.96 KB |
| ChildrenOfOneBenchmarks.Torpor Children=10 | ctrl | 354.3 μs | 376.6 μs | 11.94 KB, 11.95 KB |
| ChildrenOfOneBenchmarks.Torpor Children=100 | base | 359 μs | 381 μs | 46.05 KB |
| ChildrenOfOneBenchmarks.Torpor Children=100 | head | 366 μs | 354.9 μs | 46.05 KB, 46.07 KB |
| ChildrenOfOneBenchmarks.Torpor Children=100 | ctrl | 340.4 μs | 353.3 μs | 46.04 KB, 46.05 KB |
| ChildrenOfOneBenchmarks.TorporFetch Children=10 | base | 381.6 μs | 379.5 μs | 13.65 KB, 13.66 KB |
| ChildrenOfOneBenchmarks.TorporFetch Children=10 | head | 374.1 μs | 382.4 μs | 13.68 KB |
| ChildrenOfOneBenchmarks.TorporFetch Children=10 | ctrl | 368.3 μs | 386.5 μs | 13.65 KB, 13.66 KB |
| ChildrenOfOneBenchmarks.TorporFetch Children=100 | base | 358.5 μs | 373.1 μs | 47.77 KB |
| ChildrenOfOneBenchmarks.TorporFetch Children=100 | head | 360.3 μs | 379.6 μs | 47.79 KB, 47.8 KB |
| ChildrenOfOneBenchmarks.TorporFetch Children=100 | ctrl | 358.6 μs | 375.3 μs | 47.77 KB |
| GetByIdBenchmarks.Torpor | base | 184.9 μs | 193.2 μs | 5.08 KB, 5.09 KB |
| GetByIdBenchmarks.Torpor | head | 185.9 μs | 189 μs | 5.1 KB, 5.11 KB |
| GetByIdBenchmarks.Torpor | ctrl | 189.2 μs | 188.7 μs | 5.09 KB, 5.1 KB |
| HydrationBenchmarks.Torpor | base | 55.23 ns | 56.47 ns | 176 B |
| HydrationBenchmarks.Torpor | head | 60.93 ns | 56.94 ns | 176 B |
| HydrationBenchmarks.Torpor | ctrl | 56.62 ns | 55.74 ns | 176 B |
| HydrationBenchmarks.TorporThroughTracker | base | 63.19 ns | 63.67 ns | 176 B |
| HydrationBenchmarks.TorporThroughTracker | head | 63.22 ns | 64.2 ns | 176 B |
| HydrationBenchmarks.TorporThroughTracker | ctrl | 63.61 ns | 63.22 ns | 176 B |
| LoadManyByIdBenchmarks.Torpor Count=10 | base | 1.36 ms | 1.37 ms | 25.18 KB, 25.19 KB |
| LoadManyByIdBenchmarks.Torpor Count=10 | head | 1.297 ms | 1.364 ms | 25.18 KB, 25.2 KB |
| LoadManyByIdBenchmarks.Torpor Count=10 | ctrl | 1.336 ms | 1.361 ms | 25.19 KB |
| StatelessListBenchmarks.Dto Count=1000 | base | 1.359 ms | 1.376 ms | 207.32 KB, 207.37 KB |
| StatelessListBenchmarks.Dto Count=1000 | head | 1.398 ms | 1.373 ms | 207.32 KB, 207.33 KB |
| StatelessListBenchmarks.Dto Count=1000 | ctrl | 1.381 ms | 1.37 ms | 207.32 KB, 207.33 KB |
| StatelessListBenchmarks.ReadOnly Count=1000 | base | 2.189 ms | 2.224 ms | 941.35 KB, 941.36 KB |
| StatelessListBenchmarks.ReadOnly Count=1000 | head | 2.23 ms | 2.319 ms | 941.37 KB |
| StatelessListBenchmarks.ReadOnly Count=1000 | ctrl | 2.219 ms | 2.201 ms | 941.36 KB |
| StatelessListBenchmarks.Stateless Count=1000 | base | 2.005 ms | 2.004 ms | 727.02 KB, 727.04 KB |
| StatelessListBenchmarks.Stateless Count=1000 | head | 2.053 ms | 2.095 ms | 727.08 KB, 727.15 KB |
| StatelessListBenchmarks.Stateless Count=1000 | ctrl | 2.061 ms | 2.037 ms | 727.02 KB, 727.08 KB |
| StatelessListBenchmarks.Tracked Count=1000 | base | 2.605 ms | 2.65 ms | 1050.54 KB, 1050.55 KB |
| StatelessListBenchmarks.Tracked Count=1000 | head | 2.563 ms | 2.702 ms | 1050.56 KB, 1050.57 KB |
| StatelessListBenchmarks.Tracked Count=1000 | ctrl | 2.599 ms | 2.659 ms | 1050.55 KB |
