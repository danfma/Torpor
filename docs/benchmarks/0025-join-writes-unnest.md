# Benchmark 0025: join writes in one unnest statement against the batch (#202)

The rounds are still running; only the tables below are written so far.

Rounds: 4. Times and allocations are per operation (the measured invocation divided by 32).

### Insert: batch against unnest (decides)

| Shape | Rows | Batch P50 | Unnest P50 | Difference | Per round | Control | Control per round | Batch allocated | Unnest allocated | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| LongKeys | 1 | 233.0 μs | 288.1 μs | +23.6% | +17.1% to +37.5% | +1.8% | -3.2% to +15.0% | 2,099 B | 2,427 B | slower |
| LongKeys | 2 | 298.6 μs | 346.3 μs | +16.0% | +9.6% to +24.6% | +5.6% | -1.9% to +10.0% | 2,833 B | 2,443 B | slower |
| LongKeys | 5 | 490.5 μs | 453.7 μs | -7.5% | -9.4% to +1.0% | +0.9% | -6.0% to +5.3% | 4,779 B | 2,491 B | not distinguishable |
| LongKeys | 10 | 703.7 μs | 605.5 μs | -14.0% | -21.2% to +2.5% | +4.5% | -1.6% to +13.8% | 8,123 B | 2,573 B | not distinguishable |
| LongKeys | 100 | 4.28 ms | 3.16 ms | -26.0% | -29.1% to +7.8% | +1.1% | -6.4% to +8.3% | 67.3 KB | 4,013 B | not distinguishable |
| LongKeys | 1,000 | 38.92 ms | 28.49 ms | -26.8% | -32.4% to -10.3% | -0.9% | -3.3% to +11.5% | 654.4 KB | 18.0 KB | faster |

### Delete: batch against unnest with returned positions (decides)

| Shape | Rows | Batch P50 | Unnest P50 | Difference | Per round | Control | Control per round | Batch allocated | Unnest allocated | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| LongKeys | 1 | 171.7 μs | 252.7 μs | +47.2% | +42.8% to +49.9% | -2.8% | -9.1% to +1.0% | 2,156 B | 2,701 B | slower |
| LongKeys | 2 | 295.0 μs | 322.0 μs | +9.2% | +8.2% to +10.2% | -0.0% | -1.2% to +2.0% | 3,188 B | 3,009 B | slower |
| LongKeys | 5 | 384.9 μs | 327.3 μs | -14.9% | -16.4% to -11.3% | -1.0% | -3.2% to +3.0% | 5,127 B | 3,063 B | faster |
| LongKeys | 10 | 527.6 μs | 328.1 μs | -37.8% | -38.2% to -36.1% | -0.9% | -3.5% to +3.8% | 8,468 B | 3,140 B | faster |
| LongKeys | 100 | 3.19 ms | 1.36 ms | -57.4% | -62.3% to -52.6% | -3.0% | -13.1% to +3.8% | 67.7 KB | 4,580 B | faster |
| LongKeys | 1,000 | 27.95 ms | 5.94 ms | -78.8% | -80.3% to -78.1% | -0.7% | -5.9% to +1.6% | 654.8 KB | 18.7 KB | faster |

### Delete: batch against unnest compared by count

| Shape | Rows | Batch P50 | Counted P50 | Difference | Per round | Control | Control per round | Batch allocated | Counted allocated | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| LongKeys | 1 | 171.7 μs | 260.7 μs | +51.8% | +48.6% to +54.7% | -2.8% | -9.1% to +1.0% | 2,156 B | 2,512 B | slower |
| LongKeys | 2 | 295.0 μs | 334.2 μs | +13.3% | +12.0% to +15.4% | -0.0% | -1.2% to +2.0% | 3,188 B | 2,815 B | slower |
| LongKeys | 5 | 384.9 μs | 340.2 μs | -11.6% | -12.6% to -9.6% | -1.0% | -3.2% to +3.0% | 5,127 B | 2,868 B | faster |
| LongKeys | 10 | 527.6 μs | 341.5 μs | -35.3% | -36.1% to -34.5% | -0.9% | -3.5% to +3.8% | 8,468 B | 2,946 B | faster |
| LongKeys | 100 | 3.19 ms | 1.32 ms | -58.6% | -64.3% to -54.4% | -3.0% | -13.1% to +3.8% | 67.7 KB | 4,381 B | faster |
| LongKeys | 1,000 | 27.95 ms | 4.15 ms | -85.2% | -86.1% to -84.9% | -0.7% | -5.9% to +1.6% | 654.8 KB | 18.4 KB | faster |

### What returning the positions costs: count against positions

| Shape | Rows | Counted P50 | Positions P50 | Difference | Per round | Control | Control per round | Counted allocated | Positions allocated | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| LongKeys | 1 | 260.7 μs | 252.7 μs | -3.1% | -7.7% to +0.9% | -2.8% | -9.1% to +1.0% | 2,512 B | 2,701 B | not distinguishable |
| LongKeys | 2 | 334.2 μs | 322.0 μs | -3.7% | -5.1% to -2.9% | -0.0% | -1.2% to +2.0% | 2,815 B | 3,009 B | faster |
| LongKeys | 5 | 340.2 μs | 327.3 μs | -3.8% | -4.4% to -1.4% | -1.0% | -3.2% to +3.0% | 2,868 B | 3,063 B | faster |
| LongKeys | 10 | 341.5 μs | 328.1 μs | -3.9% | -4.4% to -0.3% | -0.9% | -3.5% to +3.8% | 2,946 B | 3,140 B | faster |
| LongKeys | 100 | 1.32 ms | 1.36 ms | +2.8% | -6.7% to +5.5% | -3.0% | -13.1% to +3.8% | 4,381 B | 4,580 B | not distinguishable |
| LongKeys | 1,000 | 4.15 ms | 5.94 ms | +43.2% | +38.5% to +47.9% | -0.7% | -5.9% to +1.6% | 18.4 KB | 18.7 KB | slower |

### Delete on a join table of about 200,000 rows, positions returned

| Shape | Rows | Batch P50 | Unnest P50 | Difference | Per round | Control | Control per round | Batch allocated | Unnest allocated | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| LongKeys | 100 | 3.19 ms | 588.7 μs | -81.5% | -82.1% to -81.1% | -0.7% | -3.4% to +2.0% | 67.7 KB | 4,569 B | faster |
| LongKeys | 1,000 | 28.65 ms | 2.72 ms | -90.5% | -90.6% to -90.2% | -0.8% | -3.4% to +2.2% | 654.8 KB | 18.6 KB | faster |

### Delete on a join table of about 200,000 rows, compared by count

| Shape | Rows | Batch P50 | Counted P50 | Difference | Per round | Control | Control per round | Batch allocated | Counted allocated | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| LongKeys | 100 | 3.19 ms | 563.6 μs | -82.3% | -82.8% to -81.5% | -0.7% | -3.4% to +2.0% | 67.7 KB | 4,390 B | faster |
| LongKeys | 1,000 | 28.65 ms | 2.81 ms | -90.2% | -90.4% to -89.9% | -0.8% | -3.4% to +2.2% | 654.8 KB | 18.4 KB | faster |

### Shapes, insert

| Shape | Rows | Batch P50 | Unnest P50 | Difference | Per round | Control | Control per round | Batch allocated | Unnest allocated | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| GuidKeys | 10 | 748.9 μs | 660.4 μs | -11.8% | -17.7% to +14.8% | -0.8% | -1.4% to +2.7% | 8,285 B | 2,726 B | not distinguishable |
| GuidKeys | 100 | 4.47 ms | 3.44 ms | -23.1% | -29.9% to -15.2% | -2.8% | -4.0% to -0.8% | 68.9 KB | 5,611 B | faster |
| ManyOwners | 10 | 726.0 μs | 628.7 μs | -13.4% | -17.8% to +25.4% | -1.0% | -3.0% to +2.2% | 8,121 B | 2,571 B | not distinguishable |
| ManyOwners | 100 | 4.35 ms | 3.13 ms | -28.0% | -32.2% to -23.6% | -2.2% | -4.3% to -0.0% | 67.3 KB | 4,009 B | faster |
| Tenant | 10 | 860.0 μs | 699.8 μs | -18.6% | -19.2% to -18.4% | -0.3% | -3.2% to +4.7% | 9,965 B | 2,805 B | faster |
| Tenant | 100 | 4.76 ms | 3.32 ms | -30.2% | -35.4% to -17.8% | -0.2% | -4.6% to +0.7% | 87.4 KB | 5,680 B | faster |

### Shapes, delete with returned positions

| Shape | Rows | Batch P50 | Unnest P50 | Difference | Per round | Control | Control per round | Batch allocated | Unnest allocated | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| GuidKeys | 10 | 551.7 μs | 338.7 μs | -38.6% | -41.3% to -36.5% | -0.9% | -4.6% to +1.9% | 8,628 B | 3,297 B | faster |
| GuidKeys | 100 | 3.34 ms | 1.49 ms | -55.3% | -57.1% to -53.7% | -2.0% | -4.6% to +1.5% | 69.3 KB | 6,178 B | faster |
| ManyOwners | 10 | 547.9 μs | 330.0 μs | -39.8% | -40.1% to -38.7% | -3.8% | -6.1% to +0.9% | 8,460 B | 3,142 B | faster |
| ManyOwners | 100 | 3.18 ms | 1.38 ms | -56.7% | -62.1% to -55.7% | -3.5% | -12.9% to -0.5% | 67.7 KB | 4,583 B | faster |
| Tenant | 10 | 582.2 μs | 364.4 μs | -37.4% | -42.0% to -36.2% | -1.5% | -8.7% to +0.7% | 10.1 KB | 3,180 B | faster |
| Tenant | 100 | 3.53 ms | 1.59 ms | -54.9% | -55.9% to -53.3% | -2.7% | -4.8% to +0.5% | 87.8 KB | 6,060 B | faster |

### The Torpor flush

"Difference" is the batch by hand minus unnest, medians, set against the whole flush.

| Operation | Rows | Flush P50 | Flush allocated | Batch by hand P50 | Batch by hand allocated | Difference (batch - unnest) | Share of the flush |
|---|---:|---:|---:|---:|---:|---:|---:|
| insert | 1 | 344.9 μs | 2,752 B | 233.0 μs | 2,099 B | -55.1 μs | -16.0% |
| insert | 2 | 415.2 μs | 3,939 B | 298.6 μs | 2,833 B | -47.7 μs | -11.5% |
| insert | 5 | 601.6 μs | 6,768 B | 490.5 μs | 4,779 B | 36.8 μs | +6.1% |
| insert | 10 | 853.9 μs | 11.6 KB | 703.7 μs | 8,123 B | 98.3 μs | +11.5% |
| insert | 100 | 4.30 ms | 96.3 KB | 4.28 ms | 67.3 KB | 1.11 ms | +25.9% |
| insert | 1,000 | 38.61 ms | 910.0 KB | 38.92 ms | 654.4 KB | 10.43 ms | +27.0% |
| delete | 1 | 241.4 μs | 2,792 B | 171.7 μs | 2,156 B | -81.0 μs | -33.6% |
| delete | 2 | 378.9 μs | 4,880 B | 295.0 μs | 3,188 B | -27.0 μs | -7.1% |
| delete | 5 | 489.0 μs | 7,398 B | 384.9 μs | 5,127 B | 57.5 μs | +11.8% |
| delete | 10 | 679.8 μs | 11.5 KB | 527.6 μs | 8,468 B | 199.6 μs | +29.4% |
| delete | 100 | 3.29 ms | 85.2 KB | 3.19 ms | 67.7 KB | 1.83 ms | +55.8% |
| delete | 1,000 | 28.07 ms | 789.8 KB | 27.95 ms | 654.8 KB | 22.01 ms | +78.4% |

### P50 of each round

| Operation | Shape | Rows | Contender | R1 | R2 | R3 | R4 | Mean, median of rounds | Allocated |
|---|---|---:|---|---:|---:|---:|---:|---:|---:|
| insert | LongKeys | 1 | batch | 245.5 μs | 216.3 μs | 241.1 μs | 224.9 μs | 237.2 μs | 2,099 B |
| insert | LongKeys | 1 | control | 237.8 μs | 233.1 μs | 236.7 μs | 258.5 μs | 241.7 μs | 2,101 B |
| insert | LongKeys | 1 | unnest | 292.2 μs | 297.4 μs | 282.4 μs | 283.9 μs | 290.1 μs | 2,427 B |
| insert | LongKeys | 1 | Torpor | 346.3 μs | 343.5 μs | 313.8 μs | 365.8 μs | 342.7 μs | 2,752 B |
| insert | LongKeys | 2 | batch | 304.2 μs | 293.1 μs | 290.4 μs | 315.2 μs | 304.1 μs | 2,833 B |
| insert | LongKeys | 2 | control | 298.4 μs | 322.3 μs | 319.4 μs | 311.6 μs | 311.5 μs | 2,835 B |
| insert | LongKeys | 2 | unnest | 333.3 μs | 365.3 μs | 346.9 μs | 345.8 μs | 344.9 μs | 2,443 B |
| insert | LongKeys | 2 | Torpor | 425.1 μs | 405.4 μs | 368.0 μs | 429.2 μs | 417.7 μs | 3,939 B |
| insert | LongKeys | 5 | batch | 484.8 μs | 473.3 μs | 496.3 μs | 501.4 μs | 485.9 μs | 4,779 B |
| insert | LongKeys | 5 | control | 455.9 μs | 498.5 μs | 504.3 μs | 491.8 μs | 488.1 μs | 4,774 B |
| insert | LongKeys | 5 | unnest | 452.0 μs | 478.2 μs | 453.4 μs | 454.1 μs | 457.5 μs | 2,491 B |
| insert | LongKeys | 5 | Torpor | 632.1 μs | 578.8 μs | 562.1 μs | 624.3 μs | 604.9 μs | 6,768 B |
| insert | LongKeys | 10 | batch | 706.1 μs | 701.4 μs | 699.5 μs | 748.2 μs | 707.0 μs | 8,123 B |
| insert | LongKeys | 10 | control | 709.2 μs | 734.1 μs | 795.9 μs | 736.3 μs | 740.1 μs | 8,119 B |
| insert | LongKeys | 10 | unnest | 617.9 μs | 719.0 μs | 593.1 μs | 589.3 μs | 608.5 μs | 2,573 B |
| insert | LongKeys | 10 | Torpor | 890.6 μs | 839.9 μs | 769.3 μs | 868.0 μs | 855.3 μs | 11.6 KB |
| insert | LongKeys | 100 | batch | 4.33 ms | 4.25 ms | 4.30 ms | 4.21 ms | 4.29 ms | 67.3 KB |
| insert | LongKeys | 100 | control | 4.06 ms | 4.60 ms | 4.52 ms | 4.13 ms | 4.32 ms | 67.3 KB |
| insert | LongKeys | 100 | unnest | 3.11 ms | 4.58 ms | 3.05 ms | 3.22 ms | 3.18 ms | 4,013 B |
| insert | LongKeys | 100 | Torpor | 4.34 ms | 4.26 ms | 4.19 ms | 4.63 ms | 4.31 ms | 96.3 KB |
| insert | LongKeys | 1,000 | batch | 38.92 ms | 38.37 ms | 39.81 ms | 38.92 ms | 39.00 ms | 654.4 KB |
| insert | LongKeys | 1,000 | control | 37.64 ms | 42.77 ms | 38.64 ms | 38.51 ms | 38.63 ms | 654.4 KB |
| insert | LongKeys | 1,000 | unnest | 27.52 ms | 29.45 ms | 26.91 ms | 34.92 ms | 28.59 ms | 18.0 KB |
| insert | LongKeys | 1,000 | Torpor | 38.52 ms | 38.71 ms | 37.35 ms | 41.58 ms | 38.69 ms | 910.0 KB |
| delete | LongKeys | 1 | batch | 172.2 μs | 176.2 μs | 167.2 μs | 171.2 μs | 174.6 μs | 2,156 B |
| delete | LongKeys | 1 | control | 169.8 μs | 178.0 μs | 164.0 μs | 155.7 μs | 168.5 μs | 2,157 B |
| delete | LongKeys | 1 | unnest | 257.2 μs | 251.5 μs | 250.6 μs | 253.8 μs | 251.2 μs | 2,701 B |
| delete | LongKeys | 1 | unnest, count | 263.0 μs | 272.5 μs | 248.4 μs | 258.4 μs | 256.5 μs | 2,512 B |
| delete | LongKeys | 1 | Torpor | 244.5 μs | 238.3 μs | 227.5 μs | 250.0 μs | 243.0 μs | 2,792 B |
| delete | LongKeys | 2 | batch | 293.8 μs | 296.1 μs | 287.5 μs | 298.6 μs | 294.9 μs | 3,188 B |
| delete | LongKeys | 2 | control | 290.2 μs | 299.5 μs | 293.2 μs | 296.7 μs | 295.2 μs | 3,188 B |
| delete | LongKeys | 2 | unnest | 323.7 μs | 320.3 μs | 316.6 μs | 324.6 μs | 321.1 μs | 3,009 B |
| delete | LongKeys | 2 | unnest, count | 334.2 μs | 337.6 μs | 331.9 μs | 334.3 μs | 332.7 μs | 2,815 B |
| delete | LongKeys | 2 | Torpor | 377.1 μs | 380.7 μs | 367.2 μs | 393.5 μs | 378.2 μs | 4,880 B |
| delete | LongKeys | 5 | batch | 384.7 μs | 385.1 μs | 371.8 μs | 389.8 μs | 385.4 μs | 5,127 B |
| delete | LongKeys | 5 | control | 372.2 μs | 379.2 μs | 383.0 μs | 382.5 μs | 379.1 μs | 5,132 B |
| delete | LongKeys | 5 | unnest | 328.9 μs | 341.5 μs | 324.9 μs | 325.7 μs | 326.5 μs | 3,063 B |
| delete | LongKeys | 5 | unnest, count | 339.8 μs | 346.4 μs | 336.1 μs | 340.6 μs | 340.5 μs | 2,868 B |
| delete | LongKeys | 5 | Torpor | 493.5 μs | 484.5 μs | 483.4 μs | 525.2 μs | 489.4 μs | 7,398 B |
| delete | LongKeys | 10 | batch | 518.3 μs | 541.9 μs | 529.4 μs | 525.9 μs | 530.1 μs | 8,468 B |
| delete | LongKeys | 10 | control | 522.8 μs | 522.8 μs | 549.3 μs | 517.2 μs | 522.4 μs | 8,482 B |
| delete | LongKeys | 10 | unnest | 327.7 μs | 346.5 μs | 328.4 μs | 324.9 μs | 327.3 μs | 3,140 B |
| delete | LongKeys | 10 | unnest, count | 339.5 μs | 347.5 μs | 343.5 μs | 336.2 μs | 341.4 μs | 2,946 B |
| delete | LongKeys | 10 | Torpor | 687.5 μs | 617.8 μs | 672.2 μs | 761.4 μs | 679.5 μs | 11.5 KB |
| delete | LongKeys | 100 | batch | 3.17 ms | 3.21 ms | 2.99 ms | 3.55 ms | 3.20 ms | 67.7 KB |
| delete | LongKeys | 100 | control | 3.00 ms | 3.12 ms | 3.11 ms | 3.09 ms | 3.11 ms | 67.7 KB |
| delete | LongKeys | 100 | unnest | 1.35 ms | 1.37 ms | 1.42 ms | 1.34 ms | 1.36 ms | 4,580 B |
| delete | LongKeys | 100 | unnest, count | 1.29 ms | 1.47 ms | 1.35 ms | 1.27 ms | 1.32 ms | 4,381 B |
| delete | LongKeys | 100 | Torpor | 3.38 ms | 3.20 ms | 3.14 ms | 3.58 ms | 3.33 ms | 85.2 KB |
| delete | LongKeys | 1,000 | batch | 27.91 ms | 27.75 ms | 27.99 ms | 29.32 ms | 27.93 ms | 654.8 KB |
| delete | LongKeys | 1,000 | control | 26.72 ms | 28.20 ms | 27.89 ms | 27.60 ms | 27.81 ms | 654.7 KB |
| delete | LongKeys | 1,000 | unnest | 5.80 ms | 6.07 ms | 6.14 ms | 5.76 ms | 5.95 ms | 18.7 KB |
| delete | LongKeys | 1,000 | unnest, count | 4.19 ms | 4.11 ms | 4.23 ms | 4.09 ms | 4.15 ms | 18.4 KB |
| delete | LongKeys | 1,000 | Torpor | 28.10 ms | 28.04 ms | 27.62 ms | 28.80 ms | 28.12 ms | 789.8 KB |
| insert | GuidKeys | 10 | batch | 748.2 μs | 749.6 μs | 752.6 μs | 725.7 μs | 746.7 μs | 8,285 B |
| insert | GuidKeys | 10 | control | 743.7 μs | 769.9 μs | 742.3 μs | 728.1 μs | 741.4 μs | 8,283 B |
| insert | GuidKeys | 10 | unnest | 615.9 μs | 690.3 μs | 630.4 μs | 833.4 μs | 658.2 μs | 2,726 B |
| insert | GuidKeys | 100 | batch | 4.50 ms | 4.56 ms | 4.44 ms | 4.22 ms | 4.47 ms | 68.9 KB |
| insert | GuidKeys | 100 | control | 4.32 ms | 4.43 ms | 4.37 ms | 4.19 ms | 4.36 ms | 68.9 KB |
| insert | GuidKeys | 100 | unnest | 3.15 ms | 3.52 ms | 3.35 ms | 3.58 ms | 3.47 ms | 5,611 B |
| insert | ManyOwners | 10 | batch | 738.8 μs | 705.2 μs | 742.5 μs | 713.2 μs | 726.6 μs | 8,121 B |
| insert | ManyOwners | 10 | control | 716.9 μs | 720.9 μs | 746.3 μs | 710.7 μs | 718.2 μs | 8,123 B |
| insert | ManyOwners | 10 | unnest | 607.4 μs | 643.1 μs | 614.3 μs | 894.4 μs | 628.8 μs | 2,571 B |
| insert | ManyOwners | 100 | batch | 4.35 ms | 4.36 ms | 4.28 ms | 4.36 ms | 4.35 ms | 67.3 KB |
| insert | ManyOwners | 100 | control | 4.23 ms | 4.33 ms | 4.28 ms | 4.17 ms | 4.29 ms | 67.3 KB |
| insert | ManyOwners | 100 | unnest | 2.95 ms | 3.33 ms | 3.07 ms | 3.20 ms | 3.20 ms | 4,009 B |
| insert | Tenant | 10 | batch | 849.2 μs | 850.2 μs | 869.8 μs | 884.3 μs | 861.0 μs | 9,965 B |
| insert | Tenant | 10 | control | 859.1 μs | 854.7 μs | 910.9 μs | 856.4 μs | 857.5 μs | 9,958 B |
| insert | Tenant | 10 | unnest | 688.0 μs | 693.5 μs | 706.0 μs | 715.0 μs | 702.4 μs | 2,805 B |
| insert | Tenant | 100 | batch | 4.73 ms | 4.72 ms | 4.78 ms | 5.11 ms | 4.77 ms | 87.4 KB |
| insert | Tenant | 100 | control | 4.68 ms | 4.66 ms | 4.81 ms | 4.87 ms | 4.75 ms | 87.4 KB |
| insert | Tenant | 100 | unnest | 3.19 ms | 3.88 ms | 3.34 ms | 3.30 ms | 3.32 ms | 5,680 B |
| delete | GuidKeys | 10 | batch | 571.9 μs | 559.3 μs | 544.1 μs | 538.1 μs | 552.9 μs | 8,628 B |
| delete | GuidKeys | 10 | control | 545.4 μs | 565.4 μs | 528.5 μs | 548.2 μs | 545.3 μs | 8,625 B |
| delete | GuidKeys | 10 | unnest | 335.6 μs | 341.7 μs | 345.4 μs | 335.3 μs | 344.2 μs | 3,297 B |
| delete | GuidKeys | 100 | batch | 3.43 ms | 3.38 ms | 3.27 ms | 3.31 ms | 3.35 ms | 69.3 KB |
| delete | GuidKeys | 100 | control | 3.28 ms | 3.43 ms | 3.18 ms | 3.28 ms | 3.29 ms | 69.2 KB |
| delete | GuidKeys | 100 | unnest | 1.47 ms | 1.52 ms | 1.52 ms | 1.47 ms | 1.50 ms | 6,178 B |
| delete | ManyOwners | 10 | batch | 527.2 μs | 552.6 μs | 547.1 μs | 548.7 μs | 544.5 μs | 8,460 B |
| delete | ManyOwners | 10 | control | 531.8 μs | 540.1 μs | 521.9 μs | 515.1 μs | 522.3 μs | 8,470 B |
| delete | ManyOwners | 10 | unnest | 322.2 μs | 332.5 μs | 327.5 μs | 336.1 μs | 330.7 μs | 3,142 B |
| delete | ManyOwners | 100 | batch | 3.08 ms | 3.19 ms | 3.17 ms | 3.53 ms | 3.20 ms | 67.7 KB |
| delete | ManyOwners | 100 | control | 3.07 ms | 3.13 ms | 3.05 ms | 3.08 ms | 3.10 ms | 67.7 KB |
| delete | ManyOwners | 100 | unnest | 1.36 ms | 1.41 ms | 1.40 ms | 1.34 ms | 1.38 ms | 4,583 B |
| delete | Tenant | 10 | batch | 578.6 μs | 585.8 μs | 577.6 μs | 622.6 μs | 581.3 μs | 10.1 KB |
| delete | Tenant | 10 | control | 573.3 μs | 589.8 μs | 573.9 μs | 568.4 μs | 572.0 μs | 10.1 KB |
| delete | Tenant | 10 | unnest | 362.2 μs | 366.6 μs | 368.6 μs | 360.9 μs | 365.0 μs | 3,180 B |
| delete | Tenant | 100 | batch | 3.50 ms | 3.58 ms | 3.50 ms | 3.57 ms | 3.57 ms | 87.8 KB |
| delete | Tenant | 100 | control | 3.51 ms | 3.48 ms | 3.39 ms | 3.40 ms | 3.45 ms | 87.8 KB |
| delete | Tenant | 100 | unnest | 1.63 ms | 1.61 ms | 1.57 ms | 1.57 ms | 1.61 ms | 6,060 B |
| delete, large table | LongKeys | 100 | batch | 3.20 ms | 3.29 ms | 3.18 ms | 3.13 ms | 3.19 ms | 67.7 KB |
| delete, large table | LongKeys | 100 | control | 3.27 ms | 3.34 ms | 3.07 ms | 3.07 ms | 3.20 ms | 67.7 KB |
| delete, large table | LongKeys | 100 | unnest | 576.2 μs | 614.4 μs | 601.1 μs | 558.9 μs | 590.8 μs | 4,569 B |
| delete, large table | LongKeys | 100 | unnest, count | 549.8 μs | 576.6 μs | 587.1 μs | 550.6 μs | 563.8 μs | 4,390 B |
| delete, large table | LongKeys | 1,000 | batch | 27.73 ms | 29.04 ms | 29.25 ms | 28.26 ms | 28.74 ms | 654.8 KB |
| delete, large table | LongKeys | 1,000 | control | 28.33 ms | 29.62 ms | 28.26 ms | 28.53 ms | 28.45 ms | 654.8 KB |
| delete, large table | LongKeys | 1,000 | unnest | 2.71 ms | 2.74 ms | 2.81 ms | 2.70 ms | 2.73 ms | 18.6 KB |
| delete, large table | LongKeys | 1,000 | unnest, count | 2.76 ms | 2.94 ms | 2.86 ms | 2.72 ms | 2.83 ms | 18.4 KB |
