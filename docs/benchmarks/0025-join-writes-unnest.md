# Benchmark 0025: join writes in one unnest statement against the batch (#202)

The rounds are still running; only the tables below are written so far.

Rounds: 6. Times and allocations are per operation (the measured invocation divided by 32).

### Insert: batch against unnest (decides)

| Shape | Rows | Batch P50 | Unnest P50 | Difference | Per round | Control | Control per round | Batch allocated | Unnest allocated | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| LongKeys | 1 | 236.4 μs | 289.6 μs | +22.5% | +17.1% to +37.5% | +1.4% | -3.2% to +15.0% | 2,101 B | 2,429 B | slower |
| LongKeys | 2 | 308.5 μs | 346.3 μs | +12.3% | +4.7% to +24.6% | +3.5% | -2.2% to +10.0% | 2,835 B | 2,441 B | slower |
| LongKeys | 5 | 490.5 μs | 453.7 μs | -7.5% | -9.4% to +1.0% | +0.9% | -6.0% to +5.5% | 4,779 B | 2,491 B | not distinguishable |
| LongKeys | 10 | 709.6 μs | 612.4 μs | -13.7% | -21.2% to +2.5% | +4.4% | -6.4% to +13.8% | 8,121 B | 2,573 B | not distinguishable |
| LongKeys | 100 | 4.28 ms | 3.16 ms | -26.0% | -32.4% to +7.8% | +4.7% | -7.9% to +23.8% | 67.3 KB | 4,013 B | not distinguishable |
| LongKeys | 1,000 | 38.92 ms | 27.91 ms | -28.3% | -36.5% to -10.3% | +1.2% | -9.9% to +11.5% | 654.4 KB | 18.0 KB | faster |

### Delete: batch against unnest with returned positions (decides)

| Shape | Rows | Batch P50 | Unnest P50 | Difference | Per round | Control | Control per round | Batch allocated | Unnest allocated | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| LongKeys | 1 | 171.7 μs | 255.5 μs | +48.8% | +42.8% to +67.4% | -1.5% | -9.1% to +10.0% | 2,155 B | 2,701 B | slower |
| LongKeys | 2 | 295.0 μs | 322.0 μs | +9.2% | +7.7% to +11.1% | +1.1% | -4.4% to +6.7% | 3,185 B | 3,012 B | slower |
| LongKeys | 5 | 384.9 μs | 327.3 μs | -14.9% | -22.0% to -11.3% | -0.5% | -5.0% to +5.8% | 5,124 B | 3,063 B | faster |
| LongKeys | 10 | 527.6 μs | 329.3 μs | -37.6% | -46.0% to -36.1% | +1.0% | -11.1% to +4.4% | 8,468 B | 3,140 B | faster |
| LongKeys | 100 | 3.19 ms | 1.36 ms | -57.5% | -62.3% to -52.6% | -2.4% | -13.1% to +9.3% | 67.7 KB | 4,580 B | faster |
| LongKeys | 1,000 | 27.95 ms | 5.94 ms | -78.8% | -80.3% to -78.1% | +0.3% | -5.9% to +17.1% | 654.8 KB | 18.7 KB | faster |

### Delete: batch against unnest compared by count

| Shape | Rows | Batch P50 | Counted P50 | Difference | Per round | Control | Control per round | Batch allocated | Counted allocated | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| LongKeys | 1 | 171.7 μs | 265.5 μs | +54.6% | +48.6% to +65.2% | -1.5% | -9.1% to +10.0% | 2,155 B | 2,513 B | slower |
| LongKeys | 2 | 295.0 μs | 334.2 μs | +13.3% | +10.8% to +15.7% | +1.1% | -4.4% to +6.7% | 3,185 B | 2,820 B | slower |
| LongKeys | 5 | 384.9 μs | 339.1 μs | -11.9% | -18.6% to -9.6% | -0.5% | -5.0% to +5.8% | 5,124 B | 2,866 B | faster |
| LongKeys | 10 | 527.6 μs | 341.5 μs | -35.3% | -42.9% to -34.5% | +1.0% | -11.1% to +4.4% | 8,468 B | 2,943 B | faster |
| LongKeys | 100 | 3.19 ms | 1.32 ms | -58.8% | -64.3% to -54.4% | -2.4% | -13.1% to +9.3% | 67.7 KB | 4,382 B | faster |
| LongKeys | 1,000 | 27.95 ms | 4.13 ms | -85.2% | -86.2% to -84.9% | +0.3% | -5.9% to +17.1% | 654.8 KB | 18.4 KB | faster |

### What returning the positions costs: count against positions

| Shape | Rows | Counted P50 | Positions P50 | Difference | Per round | Control | Control per round | Counted allocated | Positions allocated | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| LongKeys | 1 | 265.5 μs | 255.5 μs | -3.7% | -7.7% to +1.3% | -1.5% | -9.1% to +10.0% | 2,513 B | 2,701 B | not distinguishable |
| LongKeys | 2 | 334.2 μs | 322.0 μs | -3.7% | -5.1% to -2.9% | +1.1% | -4.4% to +6.7% | 2,820 B | 3,012 B | faster |
| LongKeys | 5 | 339.1 μs | 327.3 μs | -3.5% | -4.4% to -1.4% | -0.5% | -5.0% to +5.8% | 2,866 B | 3,063 B | faster |
| LongKeys | 10 | 341.5 μs | 329.3 μs | -3.6% | -5.4% to -0.3% | +1.0% | -11.1% to +4.4% | 2,943 B | 3,140 B | faster |
| LongKeys | 100 | 1.32 ms | 1.36 ms | +3.3% | -6.7% to +5.5% | -2.4% | -13.1% to +9.3% | 4,382 B | 4,580 B | not distinguishable |
| LongKeys | 1,000 | 4.13 ms | 5.94 ms | +43.6% | +38.5% to +49.3% | +0.3% | -5.9% to +17.1% | 18.4 KB | 18.7 KB | slower |

### Delete on a join table of about 200,000 rows, positions returned

| Shape | Rows | Batch P50 | Unnest P50 | Difference | Per round | Control | Control per round | Batch allocated | Unnest allocated | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| LongKeys | 100 | 3.19 ms | 573.0 μs | -82.0% | -83.0% to -81.1% | -2.9% | -7.1% to +2.0% | 67.7 KB | 4,569 B | faster |
| LongKeys | 1,000 | 28.65 ms | 2.72 ms | -90.5% | -91.4% to -90.2% | -0.8% | -11.3% to +2.2% | 654.7 KB | 18.6 KB | faster |

### Delete on a join table of about 200,000 rows, compared by count

| Shape | Rows | Batch P50 | Counted P50 | Difference | Per round | Control | Control per round | Batch allocated | Counted allocated | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| LongKeys | 100 | 3.19 ms | 559.1 μs | -82.5% | -83.1% to -81.5% | -2.9% | -7.1% to +2.0% | 67.7 KB | 4,385 B | faster |
| LongKeys | 1,000 | 28.65 ms | 2.81 ms | -90.2% | -91.1% to -89.9% | -0.8% | -11.3% to +2.2% | 654.7 KB | 18.4 KB | faster |

### Shapes, insert

| Shape | Rows | Batch P50 | Unnest P50 | Difference | Per round | Control | Control per round | Batch allocated | Unnest allocated | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| GuidKeys | 10 | 751.1 μs | 632.2 μs | -15.8% | -22.5% to +14.8% | -0.3% | -1.4% to +10.3% | 8,285 B | 2,729 B | not distinguishable |
| GuidKeys | 100 | 4.48 ms | 3.33 ms | -25.8% | -31.3% to -15.2% | -3.1% | -6.1% to -0.8% | 68.9 KB | 5,613 B | faster |
| ManyOwners | 10 | 728.3 μs | 628.7 μs | -13.7% | -17.8% to +25.4% | +0.7% | -3.9% to +21.8% | 8,121 B | 2,569 B | not distinguishable |
| ManyOwners | 100 | 4.36 ms | 3.13 ms | -28.1% | -34.3% to -23.6% | -1.5% | -5.6% to -0.0% | 67.3 KB | 4,009 B | faster |
| Tenant | 10 | 860.0 μs | 708.0 μs | -17.7% | -19.2% to -15.6% | -0.3% | -3.8% to +4.7% | 9,965 B | 2,805 B | faster |
| Tenant | 100 | 4.76 ms | 3.35 ms | -29.5% | -35.4% to -17.8% | -0.2% | -10.7% to +7.8% | 87.4 KB | 5,680 B | faster |

### Shapes, delete with returned positions

| Shape | Rows | Batch P50 | Unnest P50 | Difference | Per round | Control | Control per round | Batch allocated | Unnest allocated | Verdict |
|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| GuidKeys | 10 | 551.7 μs | 338.7 μs | -38.6% | -41.3% to -36.5% | -0.9% | -4.6% to +1.9% | 8,628 B | 3,297 B | faster |
| GuidKeys | 100 | 3.35 ms | 1.48 ms | -55.8% | -58.3% to -53.7% | -2.1% | -5.3% to +1.5% | 69.2 KB | 6,185 B | faster |
| ManyOwners | 10 | 547.9 μs | 330.0 μs | -39.8% | -43.5% to -38.0% | -3.8% | -8.1% to +0.9% | 8,465 B | 3,140 B | faster |
| ManyOwners | 100 | 3.18 ms | 1.37 ms | -57.1% | -62.1% to -55.7% | -2.5% | -12.9% to +7.4% | 67.7 KB | 4,585 B | faster |
| Tenant | 10 | 582.2 μs | 362.1 μs | -37.8% | -42.0% to -36.2% | -0.1% | -8.7% to +30.2% | 10.1 KB | 3,185 B | faster |
| Tenant | 100 | 3.57 ms | 1.58 ms | -55.8% | -61.4% to -53.3% | -2.1% | -8.8% to +10.7% | 87.8 KB | 6,063 B | faster |

### The Torpor flush

"Difference" is the batch by hand minus unnest, medians, set against the whole flush.

| Operation | Rows | Flush P50 | Flush allocated | Batch by hand P50 | Batch by hand allocated | Difference (batch - unnest) | Share of the flush |
|---|---:|---:|---:|---:|---:|---:|---:|
| insert | 1 | 353.1 μs | 2,752 B | 236.4 μs | 2,101 B | -53.1 μs | -15.0% |
| insert | 2 | 427.1 μs | 3,944 B | 308.5 μs | 2,835 B | -37.8 μs | -8.9% |
| insert | 5 | 628.2 μs | 6,768 B | 490.5 μs | 4,779 B | 36.8 μs | +5.9% |
| insert | 10 | 872.0 μs | 11.6 KB | 709.6 μs | 8,121 B | 97.1 μs | +11.1% |
| insert | 100 | 4.32 ms | 96.3 KB | 4.28 ms | 67.3 KB | 1.11 ms | +25.7% |
| insert | 1,000 | 38.61 ms | 910.0 KB | 38.92 ms | 654.4 KB | 11.01 ms | +28.5% |
| delete | 1 | 241.4 μs | 2,792 B | 171.7 μs | 2,155 B | -83.8 μs | -34.7% |
| delete | 2 | 376.0 μs | 4,884 B | 295.0 μs | 3,185 B | -27.0 μs | -7.2% |
| delete | 5 | 495.1 μs | 7,393 B | 384.9 μs | 5,124 B | 57.5 μs | +11.6% |
| delete | 10 | 691.6 μs | 11.5 KB | 527.6 μs | 8,468 B | 198.4 μs | +28.7% |
| delete | 100 | 3.34 ms | 85.2 KB | 3.19 ms | 67.7 KB | 1.84 ms | +55.0% |
| delete | 1,000 | 28.45 ms | 789.8 KB | 27.95 ms | 654.8 KB | 22.01 ms | +77.4% |

### P50 of each round

| Operation | Shape | Rows | Contender | R1 | R2 | R3 | R4 | R5 | R6 | Mean, median of rounds | Allocated |
|---|---|---:|---|---:|---:|---:|---:|---:|---:|---:|---:|
| insert | LongKeys | 1 | batch | 245.5 μs | 216.3 μs | 241.1 μs | 224.9 μs | 253.0 μs | 231.8 μs | 237.2 μs | 2,101 B |
| insert | LongKeys | 1 | control | 237.8 μs | 233.1 μs | 236.7 μs | 258.5 μs | 254.2 μs | 241.8 μs | 245.4 μs | 2,101 B |
| insert | LongKeys | 1 | unnest | 292.2 μs | 297.4 μs | 282.4 μs | 283.9 μs | 312.4 μs | 286.9 μs | 290.1 μs | 2,429 B |
| insert | LongKeys | 1 | Torpor | 346.3 μs | 343.5 μs | 313.8 μs | 365.8 μs | 360.6 μs | 360.0 μs | 352.2 μs | 2,752 B |
| insert | LongKeys | 2 | batch | 304.2 μs | 293.1 μs | 290.4 μs | 315.2 μs | 326.5 μs | 312.8 μs | 310.6 μs | 2,835 B |
| insert | LongKeys | 2 | control | 298.4 μs | 322.3 μs | 319.4 μs | 311.6 μs | 319.4 μs | 322.8 μs | 314.8 μs | 2,837 B |
| insert | LongKeys | 2 | unnest | 333.3 μs | 365.3 μs | 346.9 μs | 345.8 μs | 361.5 μs | 327.4 μs | 344.9 μs | 2,441 B |
| insert | LongKeys | 2 | Torpor | 425.1 μs | 405.4 μs | 368.0 μs | 429.2 μs | 451.5 μs | 604.4 μs | 426.3 μs | 3,944 B |
| insert | LongKeys | 5 | batch | 484.8 μs | 473.3 μs | 496.3 μs | 501.4 μs | 507.5 μs | 481.8 μs | 485.9 μs | 4,779 B |
| insert | LongKeys | 5 | control | 455.9 μs | 498.5 μs | 504.3 μs | 491.8 μs | 489.4 μs | 508.3 μs | 488.8 μs | 4,779 B |
| insert | LongKeys | 5 | unnest | 452.0 μs | 478.2 μs | 453.4 μs | 454.1 μs | 489.7 μs | 447.5 μs | 457.5 μs | 2,491 B |
| insert | LongKeys | 5 | Torpor | 632.1 μs | 578.8 μs | 562.1 μs | 624.3 μs | 641.6 μs | 848.2 μs | 630.8 μs | 6,768 B |
| insert | LongKeys | 10 | batch | 706.1 μs | 701.4 μs | 699.5 μs | 748.2 μs | 795.8 μs | 713.1 μs | 710.6 μs | 8,121 B |
| insert | LongKeys | 10 | control | 709.2 μs | 734.1 μs | 795.9 μs | 736.3 μs | 745.0 μs | 804.6 μs | 749.7 μs | 8,120 B |
| insert | LongKeys | 10 | unnest | 617.9 μs | 719.0 μs | 593.1 μs | 589.3 μs | 639.2 μs | 607.0 μs | 614.6 μs | 2,573 B |
| insert | LongKeys | 10 | Torpor | 890.6 μs | 839.9 μs | 769.3 μs | 868.0 μs | 876.0 μs | 939.6 μs | 872.9 μs | 11.6 KB |
| insert | LongKeys | 100 | batch | 4.33 ms | 4.25 ms | 4.30 ms | 4.21 ms | 4.82 ms | 4.08 ms | 4.29 ms | 67.3 KB |
| insert | LongKeys | 100 | control | 4.06 ms | 4.60 ms | 4.52 ms | 4.13 ms | 4.44 ms | 5.05 ms | 4.48 ms | 67.3 KB |
| insert | LongKeys | 100 | unnest | 3.11 ms | 4.58 ms | 3.05 ms | 3.22 ms | 3.26 ms | 3.08 ms | 3.18 ms | 4,013 B |
| insert | LongKeys | 100 | Torpor | 4.34 ms | 4.26 ms | 4.19 ms | 4.63 ms | 4.82 ms | 4.31 ms | 4.34 ms | 96.3 KB |
| insert | LongKeys | 1,000 | batch | 38.92 ms | 38.37 ms | 39.81 ms | 38.92 ms | 44.55 ms | 37.98 ms | 39.00 ms | 654.4 KB |
| insert | LongKeys | 1,000 | control | 37.64 ms | 42.77 ms | 38.64 ms | 38.51 ms | 40.15 ms | 40.63 ms | 39.26 ms | 654.4 KB |
| insert | LongKeys | 1,000 | unnest | 27.52 ms | 29.45 ms | 26.91 ms | 34.92 ms | 28.30 ms | 26.18 ms | 27.95 ms | 18.0 KB |
| insert | LongKeys | 1,000 | Torpor | 38.52 ms | 38.71 ms | 37.35 ms | 41.58 ms | 41.41 ms | 38.02 ms | 38.69 ms | 910.0 KB |
| delete | LongKeys | 1 | batch | 172.2 μs | 176.2 μs | 167.2 μs | 171.2 μs | 173.3 μs | 162.2 μs | 174.6 μs | 2,155 B |
| delete | LongKeys | 1 | control | 169.8 μs | 178.0 μs | 164.0 μs | 155.7 μs | 168.5 μs | 178.4 μs | 173.0 μs | 2,157 B |
| delete | LongKeys | 1 | unnest | 257.2 μs | 251.5 μs | 250.6 μs | 253.8 μs | 264.9 μs | 271.6 μs | 253.9 μs | 2,701 B |
| delete | LongKeys | 1 | unnest, count | 263.0 μs | 272.5 μs | 248.4 μs | 258.4 μs | 280.5 μs | 268.0 μs | 260.1 μs | 2,513 B |
| delete | LongKeys | 1 | Torpor | 244.5 μs | 238.3 μs | 227.5 μs | 250.0 μs | 251.2 μs | 238.2 μs | 243.1 μs | 2,792 B |
| delete | LongKeys | 2 | batch | 293.8 μs | 296.1 μs | 287.5 μs | 298.6 μs | 314.3 μs | 285.0 μs | 294.9 μs | 3,185 B |
| delete | LongKeys | 2 | control | 290.2 μs | 299.5 μs | 293.2 μs | 296.7 μs | 300.4 μs | 304.2 μs | 297.4 μs | 3,190 B |
| delete | LongKeys | 2 | unnest | 323.7 μs | 320.3 μs | 316.6 μs | 324.6 μs | 338.4 μs | 316.7 μs | 321.1 μs | 3,012 B |
| delete | LongKeys | 2 | unnest, count | 334.2 μs | 337.6 μs | 331.9 μs | 334.3 μs | 348.4 μs | 329.9 μs | 332.7 μs | 2,820 B |
| delete | LongKeys | 2 | Torpor | 377.1 μs | 380.7 μs | 367.2 μs | 393.5 μs | 374.8 μs | 374.3 μs | 378.2 μs | 4,884 B |
| delete | LongKeys | 5 | batch | 384.7 μs | 385.1 μs | 371.8 μs | 389.8 μs | 415.9 μs | 372.7 μs | 385.4 μs | 5,124 B |
| delete | LongKeys | 5 | control | 372.2 μs | 379.2 μs | 383.0 μs | 382.5 μs | 395.1 μs | 394.2 μs | 383.8 μs | 5,132 B |
| delete | LongKeys | 5 | unnest | 328.9 μs | 341.5 μs | 324.9 μs | 325.7 μs | 324.6 μs | 329.6 μs | 326.4 μs | 3,063 B |
| delete | LongKeys | 5 | unnest, count | 339.8 μs | 346.4 μs | 336.1 μs | 340.6 μs | 338.5 μs | 336.8 μs | 340.5 μs | 2,866 B |
| delete | LongKeys | 5 | Torpor | 493.5 μs | 484.5 μs | 483.4 μs | 525.2 μs | 518.1 μs | 496.6 μs | 494.2 μs | 7,393 B |
| delete | LongKeys | 10 | batch | 518.3 μs | 541.9 μs | 529.4 μs | 525.9 μs | 620.9 μs | 519.9 μs | 530.1 μs | 8,468 B |
| delete | LongKeys | 10 | control | 522.8 μs | 522.8 μs | 549.3 μs | 517.2 μs | 552.2 μs | 542.7 μs | 535.8 μs | 8,477 B |
| delete | LongKeys | 10 | unnest | 327.7 μs | 346.5 μs | 328.4 μs | 324.9 μs | 335.6 μs | 330.1 μs | 331.2 μs | 3,140 B |
| delete | LongKeys | 10 | unnest, count | 339.5 μs | 347.5 μs | 343.5 μs | 336.2 μs | 354.7 μs | 339.0 μs | 342.2 μs | 2,943 B |
| delete | LongKeys | 10 | Torpor | 687.5 μs | 617.8 μs | 672.2 μs | 761.4 μs | 697.3 μs | 695.7 μs | 690.1 μs | 11.5 KB |
| delete | LongKeys | 100 | batch | 3.17 ms | 3.21 ms | 2.99 ms | 3.55 ms | 3.44 ms | 3.18 ms | 3.20 ms | 67.7 KB |
| delete | LongKeys | 100 | control | 3.00 ms | 3.12 ms | 3.11 ms | 3.09 ms | 3.24 ms | 3.47 ms | 3.12 ms | 67.7 KB |
| delete | LongKeys | 100 | unnest | 1.35 ms | 1.37 ms | 1.42 ms | 1.34 ms | 1.38 ms | 1.35 ms | 1.36 ms | 4,580 B |
| delete | LongKeys | 100 | unnest, count | 1.29 ms | 1.47 ms | 1.35 ms | 1.27 ms | 1.32 ms | 1.31 ms | 1.32 ms | 4,382 B |
| delete | LongKeys | 100 | Torpor | 3.38 ms | 3.20 ms | 3.14 ms | 3.58 ms | 3.55 ms | 3.29 ms | 3.35 ms | 85.2 KB |
| delete | LongKeys | 1,000 | batch | 27.91 ms | 27.75 ms | 27.99 ms | 29.32 ms | 30.12 ms | 27.87 ms | 28.03 ms | 654.8 KB |
| delete | LongKeys | 1,000 | control | 26.72 ms | 28.20 ms | 27.89 ms | 27.60 ms | 28.83 ms | 32.62 ms | 28.10 ms | 654.8 KB |
| delete | LongKeys | 1,000 | unnest | 5.80 ms | 6.07 ms | 6.14 ms | 5.76 ms | 6.21 ms | 5.63 ms | 5.95 ms | 18.7 KB |
| delete | LongKeys | 1,000 | unnest, count | 4.19 ms | 4.11 ms | 4.23 ms | 4.09 ms | 4.16 ms | 3.99 ms | 4.15 ms | 18.4 KB |
| delete | LongKeys | 1,000 | Torpor | 28.10 ms | 28.04 ms | 27.62 ms | 28.80 ms | 30.70 ms | 29.95 ms | 28.54 ms | 789.8 KB |
| insert | GuidKeys | 10 | batch | 748.2 μs | 749.6 μs | 752.6 μs | 725.7 μs | 795.8 μs | 761.8 μs | 751.5 μs | 8,285 B |
| insert | GuidKeys | 10 | control | 743.7 μs | 769.9 μs | 742.3 μs | 728.1 μs | 877.6 μs | 753.2 μs | 748.6 μs | 8,285 B |
| insert | GuidKeys | 10 | unnest | 615.9 μs | 690.3 μs | 630.4 μs | 833.4 μs | 617.1 μs | 634.0 μs | 631.9 μs | 2,729 B |
| insert | GuidKeys | 100 | batch | 4.50 ms | 4.56 ms | 4.44 ms | 4.22 ms | 4.75 ms | 4.46 ms | 4.47 ms | 68.9 KB |
| insert | GuidKeys | 100 | control | 4.32 ms | 4.43 ms | 4.37 ms | 4.19 ms | 4.47 ms | 4.19 ms | 4.36 ms | 68.9 KB |
| insert | GuidKeys | 100 | unnest | 3.15 ms | 3.52 ms | 3.35 ms | 3.58 ms | 3.30 ms | 3.06 ms | 3.35 ms | 5,613 B |
| insert | ManyOwners | 10 | batch | 738.8 μs | 705.2 μs | 742.5 μs | 713.2 μs | 788.5 μs | 717.9 μs | 729.0 μs | 8,121 B |
| insert | ManyOwners | 10 | control | 716.9 μs | 720.9 μs | 746.3 μs | 710.7 μs | 757.9 μs | 874.4 μs | 733.7 μs | 8,121 B |
| insert | ManyOwners | 10 | unnest | 607.4 μs | 643.1 μs | 614.3 μs | 894.4 μs | 667.1 μs | 601.4 μs | 628.8 μs | 2,569 B |
| insert | ManyOwners | 100 | batch | 4.35 ms | 4.36 ms | 4.28 ms | 4.36 ms | 4.56 ms | 4.57 ms | 4.38 ms | 67.3 KB |
| insert | ManyOwners | 100 | control | 4.23 ms | 4.33 ms | 4.28 ms | 4.17 ms | 4.38 ms | 4.31 ms | 4.32 ms | 67.3 KB |
| insert | ManyOwners | 100 | unnest | 2.95 ms | 3.33 ms | 3.07 ms | 3.20 ms | 3.38 ms | 3.00 ms | 3.20 ms | 4,009 B |
| insert | Tenant | 10 | batch | 849.2 μs | 850.2 μs | 869.8 μs | 884.3 μs | 902.1 μs | 841.0 μs | 861.0 μs | 9,965 B |
| insert | Tenant | 10 | control | 859.1 μs | 854.7 μs | 910.9 μs | 856.4 μs | 868.1 μs | 816.0 μs | 857.5 μs | 9,961 B |
| insert | Tenant | 10 | unnest | 688.0 μs | 693.5 μs | 706.0 μs | 715.0 μs | 732.0 μs | 709.9 μs | 708.2 μs | 2,805 B |
| insert | Tenant | 100 | batch | 4.73 ms | 4.72 ms | 4.78 ms | 5.11 ms | 5.22 ms | 4.69 ms | 4.77 ms | 87.4 KB |
| insert | Tenant | 100 | control | 4.68 ms | 4.66 ms | 4.81 ms | 4.87 ms | 4.66 ms | 5.06 ms | 4.75 ms | 87.4 KB |
| insert | Tenant | 100 | unnest | 3.19 ms | 3.88 ms | 3.34 ms | 3.30 ms | 3.57 ms | 3.37 ms | 3.35 ms | 5,680 B |
| delete | GuidKeys | 10 | batch | 571.9 μs | 559.3 μs | 544.1 μs | 538.1 μs | 581.0 μs | 541.6 μs | 552.9 μs | 8,628 B |
| delete | GuidKeys | 10 | control | 545.4 μs | 565.4 μs | 528.5 μs | 548.2 μs | 554.9 μs | 535.5 μs | 545.3 μs | 8,627 B |
| delete | GuidKeys | 10 | unnest | 335.6 μs | 341.7 μs | 345.4 μs | 335.3 μs | 348.7 μs | 330.3 μs | 344.1 μs | 3,297 B |
| delete | GuidKeys | 100 | batch | 3.43 ms | 3.38 ms | 3.27 ms | 3.31 ms | 3.56 ms | 3.31 ms | 3.37 ms | 69.2 KB |
| delete | GuidKeys | 100 | control | 3.28 ms | 3.43 ms | 3.18 ms | 3.28 ms | 3.37 ms | 3.19 ms | 3.29 ms | 69.2 KB |
| delete | GuidKeys | 100 | unnest | 1.47 ms | 1.52 ms | 1.52 ms | 1.47 ms | 1.48 ms | 1.45 ms | 1.48 ms | 6,185 B |
| delete | ManyOwners | 10 | batch | 527.2 μs | 552.6 μs | 547.1 μs | 548.7 μs | 592.7 μs | 527.5 μs | 544.5 μs | 8,465 B |
| delete | ManyOwners | 10 | control | 531.8 μs | 540.1 μs | 521.9 μs | 515.1 μs | 544.9 μs | 509.7 μs | 522.3 μs | 8,468 B |
| delete | ManyOwners | 10 | unnest | 322.2 μs | 332.5 μs | 327.5 μs | 336.1 μs | 334.9 μs | 327.2 μs | 331.0 μs | 3,140 B |
| delete | ManyOwners | 100 | batch | 3.08 ms | 3.19 ms | 3.17 ms | 3.53 ms | 3.59 ms | 3.06 ms | 3.20 ms | 67.7 KB |
| delete | ManyOwners | 100 | control | 3.07 ms | 3.13 ms | 3.05 ms | 3.08 ms | 3.33 ms | 3.29 ms | 3.12 ms | 67.7 KB |
| delete | ManyOwners | 100 | unnest | 1.36 ms | 1.41 ms | 1.40 ms | 1.34 ms | 1.37 ms | 1.35 ms | 1.36 ms | 4,585 B |
| delete | Tenant | 10 | batch | 578.6 μs | 585.8 μs | 577.6 μs | 622.6 μs | 605.6 μs | 568.9 μs | 581.3 μs | 10.1 KB |
| delete | Tenant | 10 | control | 573.3 μs | 589.8 μs | 573.9 μs | 568.4 μs | 611.3 μs | 740.7 μs | 581.6 μs | 10.1 KB |
| delete | Tenant | 10 | unnest | 362.2 μs | 366.6 μs | 368.6 μs | 360.9 μs | 360.7 μs | 361.9 μs | 364.0 μs | 3,185 B |
| delete | Tenant | 100 | batch | 3.50 ms | 3.58 ms | 3.50 ms | 3.57 ms | 3.72 ms | 4.04 ms | 3.61 ms | 87.8 KB |
| delete | Tenant | 100 | control | 3.51 ms | 3.48 ms | 3.39 ms | 3.40 ms | 4.11 ms | 3.69 ms | 3.52 ms | 87.8 KB |
| delete | Tenant | 100 | unnest | 1.63 ms | 1.61 ms | 1.57 ms | 1.57 ms | 1.58 ms | 1.56 ms | 1.58 ms | 6,063 B |
| delete, large table | LongKeys | 100 | batch | 3.20 ms | 3.29 ms | 3.18 ms | 3.13 ms | 3.36 ms | 3.09 ms | 3.19 ms | 67.7 KB |
| delete, large table | LongKeys | 100 | control | 3.27 ms | 3.34 ms | 3.07 ms | 3.07 ms | 3.12 ms | 3.00 ms | 3.14 ms | 67.7 KB |
| delete, large table | LongKeys | 100 | unnest | 576.2 μs | 614.4 μs | 601.1 μs | 558.9 μs | 569.7 μs | 564.5 μs | 576.9 μs | 4,569 B |
| delete, large table | LongKeys | 100 | unnest, count | 549.8 μs | 576.6 μs | 587.1 μs | 550.6 μs | 567.5 μs | 533.2 μs | 560.3 μs | 4,385 B |
| delete, large table | LongKeys | 1,000 | batch | 27.73 ms | 29.04 ms | 29.25 ms | 28.26 ms | 32.39 ms | 27.83 ms | 28.74 ms | 654.7 KB |
| delete, large table | LongKeys | 1,000 | control | 28.33 ms | 29.62 ms | 28.26 ms | 28.53 ms | 28.72 ms | 27.88 ms | 28.45 ms | 654.8 KB |
| delete, large table | LongKeys | 1,000 | unnest | 2.71 ms | 2.74 ms | 2.81 ms | 2.70 ms | 2.77 ms | 2.68 ms | 2.73 ms | 18.6 KB |
| delete, large table | LongKeys | 1,000 | unnest, count | 2.76 ms | 2.94 ms | 2.86 ms | 2.72 ms | 2.87 ms | 2.71 ms | 2.83 ms | 18.4 KB |
