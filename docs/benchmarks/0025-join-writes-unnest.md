# Benchmark 0025: join writes in one unnest statement against the batch (#202)

The rounds are still running; only the tables below are written so far.

Rounds: 2. Times and allocations are per operation (the measured invocation divided by 32).

### Insert: batch against unnest (decides)

| Shape | Rows | Batch P50 | Unnest P50 | Difference | Per round | Control | Control per round | Batch allocated | Unnest allocated | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| LongKeys | 1 | 230.9 μs | 294.8 μs | +27.7% | +19.0% to +37.5% | +2.0% | -3.2% to +7.8% | 2,099 B | 2,430 B | slower |
| LongKeys | 2 | 298.6 μs | 349.3 μs | +17.0% | +9.6% to +24.6% | +3.9% | -1.9% to +10.0% | 2,835 B | 2,441 B | slower |
| LongKeys | 5 | 479.1 μs | 465.1 μs | -2.9% | -6.8% to +1.0% | -0.4% | -6.0% to +5.3% | 4,776 B | 2,494 B | not distinguishable |
| LongKeys | 10 | 703.7 μs | 668.5 μs | -5.0% | -12.5% to +2.5% | +2.5% | +0.5% to +4.7% | 8,123 B | 2,574 B | not distinguishable |
| LongKeys | 100 | 4.29 ms | 3.85 ms | -10.4% | -28.3% to +7.8% | +0.9% | -6.4% to +8.3% | 67.3 KB | 4,029 B | not distinguishable |
| LongKeys | 1,000 | 38.65 ms | 28.49 ms | -26.3% | -29.3% to -23.2% | +4.0% | -3.3% to +11.5% | 654.4 KB | 18.0 KB | faster |

### Delete: batch against unnest with returned positions (decides)

| Shape | Rows | Batch P50 | Unnest P50 | Difference | Per round | Control | Control per round | Batch allocated | Unnest allocated | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| LongKeys | 1 | 174.2 μs | 254.4 μs | +46.1% | +42.8% to +49.4% | -0.1% | -1.4% to +1.0% | 2,162 B | 2,699 B | slower |
| LongKeys | 2 | 295.0 μs | 322.0 μs | +9.2% | +8.2% to +10.2% | -0.0% | -1.2% to +1.1% | 3,185 B | 3,007 B | slower |
| LongKeys | 5 | 384.9 μs | 335.2 μs | -12.9% | -14.5% to -11.3% | -2.4% | -3.2% to -1.5% | 5,127 B | 3,060 B | faster |
| LongKeys | 10 | 530.1 μs | 337.1 μs | -36.4% | -36.8% to -36.1% | -1.4% | -3.5% to +0.9% | 8,471 B | 3,138 B | faster |
| LongKeys | 100 | 3.19 ms | 1.36 ms | -57.4% | -57.5% to -57.4% | -4.0% | -5.4% to -2.7% | 67.7 KB | 4,578 B | faster |
| LongKeys | 1,000 | 27.83 ms | 5.94 ms | -78.7% | -79.2% to -78.1% | -1.3% | -4.3% to +1.6% | 654.8 KB | 18.6 KB | faster |

### Delete: batch against unnest compared by count

| Shape | Rows | Batch P50 | Counted P50 | Difference | Per round | Control | Control per round | Batch allocated | Counted allocated | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| LongKeys | 1 | 174.2 μs | 267.7 μs | +53.7% | +52.7% to +54.7% | -0.1% | -1.4% to +1.0% | 2,162 B | 2,512 B | slower |
| LongKeys | 2 | 295.0 μs | 335.9 μs | +13.9% | +13.7% to +14.0% | -0.0% | -1.2% to +1.1% | 3,185 B | 2,814 B | slower |
| LongKeys | 5 | 384.9 μs | 343.1 μs | -10.8% | -11.7% to -10.0% | -2.4% | -3.2% to -1.5% | 5,127 B | 2,859 B | faster |
| LongKeys | 10 | 530.1 μs | 343.5 μs | -35.2% | -35.9% to -34.5% | -1.4% | -3.5% to +0.9% | 8,471 B | 2,945 B | faster |
| LongKeys | 100 | 3.19 ms | 1.38 ms | -56.9% | -59.4% to -54.4% | -4.0% | -5.4% to -2.7% | 67.7 KB | 4,380 B | faster |
| LongKeys | 1,000 | 27.83 ms | 4.15 ms | -85.1% | -85.2% to -85.0% | -1.3% | -4.3% to +1.6% | 654.8 KB | 18.4 KB | faster |

### What returning the positions costs: count against positions

| Shape | Rows | Counted P50 | Positions P50 | Difference | Per round | Control | Control per round | Counted allocated | Positions allocated | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| LongKeys | 1 | 267.7 μs | 254.4 μs | -5.0% | -7.7% to -2.2% | -0.1% | -1.4% to +1.0% | 2,512 B | 2,699 B | faster |
| LongKeys | 2 | 335.9 μs | 322.0 μs | -4.1% | -5.1% to -3.1% | -0.0% | -1.2% to +1.1% | 2,814 B | 3,007 B | faster |
| LongKeys | 5 | 343.1 μs | 335.2 μs | -2.3% | -3.2% to -1.4% | -2.4% | -3.2% to -1.5% | 2,859 B | 3,060 B | not distinguishable |
| LongKeys | 10 | 343.5 μs | 337.1 μs | -1.9% | -3.5% to -0.3% | -1.4% | -3.5% to +0.9% | 2,945 B | 3,138 B | faster |
| LongKeys | 100 | 1.38 ms | 1.36 ms | -1.4% | -6.7% to +4.6% | -4.0% | -5.4% to -2.7% | 4,380 B | 4,578 B | not distinguishable |
| LongKeys | 1,000 | 4.15 ms | 5.94 ms | +43.2% | +38.5% to +47.9% | -1.3% | -4.3% to +1.6% | 18.4 KB | 18.6 KB | slower |

### Delete on a join table of about 200,000 rows, positions returned

| Shape | Rows | Batch P50 | Unnest P50 | Difference | Per round | Control | Control per round | Batch allocated | Unnest allocated | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| LongKeys | 100 | 3.24 ms | 595.3 μs | -81.6% | -82.0% to -81.3% | +1.9% | +1.8% to +2.0% | 67.7 KB | 4,582 B | faster |
| LongKeys | 1,000 | 28.38 ms | 2.72 ms | -90.4% | -90.6% to -90.2% | +2.1% | +2.0% to +2.2% | 654.8 KB | 18.6 KB | faster |

### Delete on a join table of about 200,000 rows, compared by count

| Shape | Rows | Batch P50 | Counted P50 | Difference | Per round | Control | Control per round | Batch allocated | Counted allocated | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| LongKeys | 100 | 3.24 ms | 563.2 μs | -82.6% | -82.8% to -82.4% | +1.9% | +1.8% to +2.0% | 67.7 KB | 4,385 B | faster |
| LongKeys | 1,000 | 28.38 ms | 2.85 ms | -90.0% | -90.0% to -89.9% | +2.1% | +2.0% to +2.2% | 654.8 KB | 18.4 KB | faster |

### Shapes, insert

| Shape | Rows | Batch P50 | Unnest P50 | Difference | Per round | Control | Control per round | Batch allocated | Unnest allocated | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| GuidKeys | 10 | 748.9 μs | 653.1 μs | -12.8% | -17.7% to -7.9% | +1.1% | -0.6% to +2.7% | 8,286 B | 2,728 B | faster |
| GuidKeys | 100 | 4.53 ms | 3.34 ms | -26.4% | -29.9% to -22.9% | -3.4% | -4.0% to -2.9% | 68.9 KB | 5,611 B | faster |
| ManyOwners | 10 | 722.0 μs | 625.2 μs | -13.4% | -17.8% to -8.8% | -0.4% | -3.0% to +2.2% | 8,123 B | 2,570 B | faster |
| ManyOwners | 100 | 4.36 ms | 3.14 ms | -27.9% | -32.2% to -23.6% | -1.7% | -2.6% to -0.8% | 67.3 KB | 4,011 B | faster |
| Tenant | 10 | 849.7 μs | 690.8 μs | -18.7% | -19.0% to -18.4% | +0.8% | +0.5% to +1.2% | 9,965 B | 2,800 B | faster |
| Tenant | 100 | 4.73 ms | 3.54 ms | -25.2% | -32.7% to -17.8% | -1.2% | -1.3% to -1.0% | 87.4 KB | 5,683 B | faster |

### Shapes, delete with returned positions

| Shape | Rows | Batch P50 | Unnest P50 | Difference | Per round | Control | Control per round | Batch allocated | Unnest allocated | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| GuidKeys | 10 | 565.6 μs | 338.7 μs | -40.1% | -41.3% to -38.9% | -1.8% | -4.6% to +1.1% | 8,625 B | 3,300 B | faster |
| GuidKeys | 100 | 3.41 ms | 1.50 ms | -56.1% | -57.1% to -55.0% | -1.6% | -4.6% to +1.5% | 69.3 KB | 6,169 B | faster |
| ManyOwners | 10 | 539.9 μs | 327.4 μs | -39.4% | -39.8% to -38.9% | -0.7% | -2.3% to +0.9% | 8,463 B | 3,134 B | faster |
| ManyOwners | 100 | 3.14 ms | 1.39 ms | -55.8% | -55.9% to -55.7% | -1.3% | -2.0% to -0.5% | 67.7 KB | 4,585 B | faster |
| Tenant | 10 | 582.2 μs | 364.4 μs | -37.4% | -37.4% to -37.4% | -0.1% | -0.9% to +0.7% | 10.1 KB | 3,188 B | faster |
| Tenant | 100 | 3.54 ms | 1.62 ms | -54.2% | -55.0% to -53.3% | -1.1% | -2.7% to +0.5% | 87.7 KB | 6,074 B | faster |

### The Torpor flush

"Difference" is the batch by hand minus unnest, medians, set against the whole flush.

| Operation | Rows | Flush P50 | Flush allocated | Batch by hand P50 | Batch by hand allocated | Difference (batch - unnest) | Share of the flush |
|---|---:|---:|---:|---:|---:|---:|---:|
| insert | 1 | 344.9 μs | 2,752 B | 230.9 μs | 2,099 B | -63.9 μs | -18.5% |
| insert | 2 | 415.2 μs | 3,939 B | 298.6 μs | 2,835 B | -50.7 μs | -12.2% |
| insert | 5 | 605.5 μs | 6,768 B | 479.1 μs | 4,776 B | 14.0 μs | +2.3% |
| insert | 10 | 865.2 μs | 11.6 KB | 703.7 μs | 8,123 B | 35.3 μs | +4.1% |
| insert | 100 | 4.30 ms | 96.3 KB | 4.29 ms | 67.3 KB | 447.0 μs | +10.4% |
| insert | 1,000 | 38.61 ms | 910.0 KB | 38.65 ms | 654.4 KB | 10.16 ms | +26.3% |
| delete | 1 | 241.4 μs | 2,787 B | 174.2 μs | 2,162 B | -80.2 μs | -33.2% |
| delete | 2 | 378.9 μs | 4,880 B | 295.0 μs | 3,185 B | -27.0 μs | -7.1% |
| delete | 5 | 489.0 μs | 7,407 B | 384.9 μs | 5,127 B | 49.6 μs | +10.2% |
| delete | 10 | 652.6 μs | 11.5 KB | 530.1 μs | 8,471 B | 193.0 μs | +29.6% |
| delete | 100 | 3.29 ms | 85.2 KB | 3.19 ms | 67.7 KB | 1.83 ms | +55.8% |
| delete | 1,000 | 28.07 ms | 789.8 KB | 27.83 ms | 654.8 KB | 21.89 ms | +78.0% |

### P50 of each round

| Operation | Shape | Rows | Contender | R1 | R2 | Mean, median of rounds | Allocated |
|---|---|---:|---|---:|---:|---:|---:|
| insert | LongKeys | 1 | batch | 245.5 μs | 216.3 μs | 237.3 μs | 2,099 B |
| insert | LongKeys | 1 | control | 237.8 μs | 233.1 μs | 241.0 μs | 2,098 B |
| insert | LongKeys | 1 | unnest | 292.2 μs | 297.4 μs | 294.3 μs | 2,430 B |
| insert | LongKeys | 1 | Torpor | 346.3 μs | 343.5 μs | 342.7 μs | 2,752 B |
| insert | LongKeys | 2 | batch | 304.2 μs | 293.1 μs | 304.2 μs | 2,835 B |
| insert | LongKeys | 2 | control | 298.4 μs | 322.3 μs | 312.1 μs | 2,835 B |
| insert | LongKeys | 2 | unnest | 333.3 μs | 365.3 μs | 347.9 μs | 2,441 B |
| insert | LongKeys | 2 | Torpor | 425.1 μs | 405.4 μs | 417.7 μs | 3,939 B |
| insert | LongKeys | 5 | batch | 484.8 μs | 473.3 μs | 483.3 μs | 4,776 B |
| insert | LongKeys | 5 | control | 455.9 μs | 498.5 μs | 480.7 μs | 4,779 B |
| insert | LongKeys | 5 | unnest | 452.0 μs | 478.2 μs | 467.8 μs | 2,494 B |
| insert | LongKeys | 5 | Torpor | 632.1 μs | 578.8 μs | 609.9 μs | 6,768 B |
| insert | LongKeys | 10 | batch | 706.1 μs | 701.4 μs | 707.0 μs | 8,123 B |
| insert | LongKeys | 10 | control | 709.2 μs | 734.1 μs | 727.3 μs | 8,117 B |
| insert | LongKeys | 10 | unnest | 617.9 μs | 719.0 μs | 667.6 μs | 2,574 B |
| insert | LongKeys | 10 | Torpor | 890.6 μs | 839.9 μs | 868.8 μs | 11.6 KB |
| insert | LongKeys | 100 | batch | 4.33 ms | 4.25 ms | 4.31 ms | 67.3 KB |
| insert | LongKeys | 100 | control | 4.06 ms | 4.60 ms | 4.35 ms | 67.3 KB |
| insert | LongKeys | 100 | unnest | 3.11 ms | 4.58 ms | 3.84 ms | 4,029 B |
| insert | LongKeys | 100 | Torpor | 4.34 ms | 4.26 ms | 4.31 ms | 96.3 KB |
| insert | LongKeys | 1,000 | batch | 38.92 ms | 38.37 ms | 38.69 ms | 654.4 KB |
| insert | LongKeys | 1,000 | control | 37.64 ms | 42.77 ms | 40.17 ms | 654.4 KB |
| insert | LongKeys | 1,000 | unnest | 27.52 ms | 29.45 ms | 28.59 ms | 18.0 KB |
| insert | LongKeys | 1,000 | Torpor | 38.52 ms | 38.71 ms | 38.69 ms | 910.0 KB |
| delete | LongKeys | 1 | batch | 172.2 μs | 176.2 μs | 175.6 μs | 2,162 B |
| delete | LongKeys | 1 | control | 169.8 μs | 178.0 μs | 173.2 μs | 2,157 B |
| delete | LongKeys | 1 | unnest | 257.2 μs | 251.5 μs | 251.2 μs | 2,699 B |
| delete | LongKeys | 1 | unnest, count | 263.0 μs | 272.5 μs | 262.6 μs | 2,512 B |
| delete | LongKeys | 1 | Torpor | 244.5 μs | 238.3 μs | 243.0 μs | 2,787 B |
| delete | LongKeys | 2 | batch | 293.8 μs | 296.1 μs | 295.7 μs | 3,185 B |
| delete | LongKeys | 2 | control | 290.2 μs | 299.5 μs | 294.7 μs | 3,175 B |
| delete | LongKeys | 2 | unnest | 323.7 μs | 320.3 μs | 321.1 μs | 3,007 B |
| delete | LongKeys | 2 | unnest, count | 334.2 μs | 337.6 μs | 333.4 μs | 2,814 B |
| delete | LongKeys | 2 | Torpor | 377.1 μs | 380.7 μs | 378.2 μs | 4,880 B |
| delete | LongKeys | 5 | batch | 384.7 μs | 385.1 μs | 386.1 μs | 5,127 B |
| delete | LongKeys | 5 | control | 372.2 μs | 379.2 μs | 376.2 μs | 5,124 B |
| delete | LongKeys | 5 | unnest | 328.9 μs | 341.5 μs | 335.1 μs | 3,060 B |
| delete | LongKeys | 5 | unnest, count | 339.8 μs | 346.4 μs | 344.3 μs | 2,859 B |
| delete | LongKeys | 5 | Torpor | 493.5 μs | 484.5 μs | 489.0 μs | 7,407 B |
| delete | LongKeys | 10 | batch | 518.3 μs | 541.9 μs | 529.6 μs | 8,471 B |
| delete | LongKeys | 10 | control | 522.8 μs | 522.8 μs | 522.4 μs | 8,482 B |
| delete | LongKeys | 10 | unnest | 327.7 μs | 346.5 μs | 337.5 μs | 3,138 B |
| delete | LongKeys | 10 | unnest, count | 339.5 μs | 347.5 μs | 344.0 μs | 2,945 B |
| delete | LongKeys | 10 | Torpor | 687.5 μs | 617.8 μs | 654.6 μs | 11.5 KB |
| delete | LongKeys | 100 | batch | 3.17 ms | 3.21 ms | 3.20 ms | 67.7 KB |
| delete | LongKeys | 100 | control | 3.00 ms | 3.12 ms | 3.07 ms | 67.7 KB |
| delete | LongKeys | 100 | unnest | 1.35 ms | 1.37 ms | 1.36 ms | 4,578 B |
| delete | LongKeys | 100 | unnest, count | 1.29 ms | 1.47 ms | 1.38 ms | 4,380 B |
| delete | LongKeys | 100 | Torpor | 3.38 ms | 3.20 ms | 3.33 ms | 85.2 KB |
| delete | LongKeys | 1,000 | batch | 27.91 ms | 27.75 ms | 27.87 ms | 654.8 KB |
| delete | LongKeys | 1,000 | control | 26.72 ms | 28.20 ms | 27.56 ms | 654.8 KB |
| delete | LongKeys | 1,000 | unnest | 5.80 ms | 6.07 ms | 5.94 ms | 18.6 KB |
| delete | LongKeys | 1,000 | unnest, count | 4.19 ms | 4.11 ms | 4.15 ms | 18.4 KB |
| delete | LongKeys | 1,000 | Torpor | 28.10 ms | 28.04 ms | 28.12 ms | 789.8 KB |
| insert | GuidKeys | 10 | batch | 748.2 μs | 749.6 μs | 751.5 μs | 8,286 B |
| insert | GuidKeys | 10 | control | 743.7 μs | 769.9 μs | 754.8 μs | 8,283 B |
| insert | GuidKeys | 10 | unnest | 615.9 μs | 690.3 μs | 654.2 μs | 2,728 B |
| insert | GuidKeys | 100 | batch | 4.50 ms | 4.56 ms | 4.54 ms | 68.9 KB |
| insert | GuidKeys | 100 | control | 4.32 ms | 4.43 ms | 4.39 ms | 68.9 KB |
| insert | GuidKeys | 100 | unnest | 3.15 ms | 3.52 ms | 3.36 ms | 5,611 B |
| insert | ManyOwners | 10 | batch | 738.8 μs | 705.2 μs | 725.7 μs | 8,123 B |
| insert | ManyOwners | 10 | control | 716.9 μs | 720.9 μs | 718.2 μs | 8,123 B |
| insert | ManyOwners | 10 | unnest | 607.4 μs | 643.1 μs | 624.7 μs | 2,570 B |
| insert | ManyOwners | 100 | batch | 4.35 ms | 4.36 ms | 4.35 ms | 67.3 KB |
| insert | ManyOwners | 100 | control | 4.23 ms | 4.33 ms | 4.29 ms | 67.3 KB |
| insert | ManyOwners | 100 | unnest | 2.95 ms | 3.33 ms | 3.16 ms | 4,011 B |
| insert | Tenant | 10 | batch | 849.2 μs | 850.2 μs | 851.0 μs | 9,965 B |
| insert | Tenant | 10 | control | 859.1 μs | 854.7 μs | 857.5 μs | 9,958 B |
| insert | Tenant | 10 | unnest | 688.0 μs | 693.5 μs | 689.8 μs | 2,800 B |
| insert | Tenant | 100 | batch | 4.73 ms | 4.72 ms | 4.74 ms | 87.4 KB |
| insert | Tenant | 100 | control | 4.68 ms | 4.66 ms | 4.67 ms | 87.4 KB |
| insert | Tenant | 100 | unnest | 3.19 ms | 3.88 ms | 3.53 ms | 5,683 B |
| delete | GuidKeys | 10 | batch | 571.9 μs | 559.3 μs | 578.3 μs | 8,625 B |
| delete | GuidKeys | 10 | control | 545.4 μs | 565.4 μs | 553.4 μs | 8,624 B |
| delete | GuidKeys | 10 | unnest | 335.6 μs | 341.7 μs | 344.2 μs | 3,300 B |
| delete | GuidKeys | 100 | batch | 3.43 ms | 3.38 ms | 3.42 ms | 69.3 KB |
| delete | GuidKeys | 100 | control | 3.28 ms | 3.43 ms | 3.36 ms | 69.2 KB |
| delete | GuidKeys | 100 | unnest | 1.47 ms | 1.52 ms | 1.50 ms | 6,169 B |
| delete | ManyOwners | 10 | batch | 527.2 μs | 552.6 μs | 535.2 μs | 8,463 B |
| delete | ManyOwners | 10 | control | 531.8 μs | 540.1 μs | 533.4 μs | 8,470 B |
| delete | ManyOwners | 10 | unnest | 322.2 μs | 332.5 μs | 326.6 μs | 3,134 B |
| delete | ManyOwners | 100 | batch | 3.08 ms | 3.19 ms | 3.15 ms | 67.7 KB |
| delete | ManyOwners | 100 | control | 3.07 ms | 3.13 ms | 3.12 ms | 67.7 KB |
| delete | ManyOwners | 100 | unnest | 1.36 ms | 1.41 ms | 1.40 ms | 4,585 B |
| delete | Tenant | 10 | batch | 578.6 μs | 585.8 μs | 581.3 μs | 10.1 KB |
| delete | Tenant | 10 | control | 573.3 μs | 589.8 μs | 580.5 μs | 10.1 KB |
| delete | Tenant | 10 | unnest | 362.2 μs | 366.6 μs | 365.0 μs | 3,188 B |
| delete | Tenant | 100 | batch | 3.50 ms | 3.58 ms | 3.56 ms | 87.7 KB |
| delete | Tenant | 100 | control | 3.51 ms | 3.48 ms | 3.52 ms | 87.8 KB |
| delete | Tenant | 100 | unnest | 1.63 ms | 1.61 ms | 1.65 ms | 6,074 B |
| delete, large table | LongKeys | 100 | batch | 3.20 ms | 3.29 ms | 3.25 ms | 67.7 KB |
| delete, large table | LongKeys | 100 | control | 3.27 ms | 3.34 ms | 3.30 ms | 67.7 KB |
| delete, large table | LongKeys | 100 | unnest | 576.2 μs | 614.4 μs | 597.9 μs | 4,582 B |
| delete, large table | LongKeys | 100 | unnest, count | 549.8 μs | 576.6 μs | 563.8 μs | 4,385 B |
| delete, large table | LongKeys | 1,000 | batch | 27.73 ms | 29.04 ms | 28.45 ms | 654.8 KB |
| delete, large table | LongKeys | 1,000 | control | 28.33 ms | 29.62 ms | 29.21 ms | 654.8 KB |
| delete, large table | LongKeys | 1,000 | unnest | 2.71 ms | 2.74 ms | 2.73 ms | 18.6 KB |
| delete, large table | LongKeys | 1,000 | unnest, count | 2.76 ms | 2.94 ms | 2.85 ms | 18.4 KB |
