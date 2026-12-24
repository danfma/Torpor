# Benchmark 0027: join writes through the flush, one statement against a command per link (#202)

Benchmark note 0025 measured the two statements by hand (branch `perf/202-unnest-join-writes`, not
on `main` when this was written). This note measures a Torpor flush, `main` (`ca608af`) against the
branch that built Slice 5 of ADR-0035, and sets the two thresholds.

## Verdict

- **Inserts: one statement from 10 links.** Faster with all four key shapes at every size measured
  (10, 20, 50, 100).
- **Deletes: one statement from 7 links.** At 5 rows it was 12% to 17% slower than a command per
  link, and at 6 still 5% slower with a composite key. At 7 no shape is slower; at 8 all are faster.
- **A supplied connection** not yet asked about arrays groups only from 50 links.
- **Below the thresholds there is no regression** at 1, 2 or 5 rows: time is within the control and
  a flush allocates less than on `main`. A flat update with a generated version allocates the same.

## Method

- A console harness with its own mappings, built unchanged against each tree, times
  `FlushAsync` alone. Sessions are loaded and changed before the clock starts, and the join table is
  restored and analyzed before each iteration. 32 flushes an iteration (8 at 100 rows, 2 at 1,000),
  12 warm-up iterations and 40 measured (30 at 1,000). A time is the median iteration over its
  flushes; bytes are `GC.GetTotalAllocatedBytes`.
- Each round runs the processes in the order main, branch, branch, main. 6 rounds. "Difference" is
  the median over rounds of branch over main, "Control" the second `main` run over the first. A row
  is *faster* or *slower* only when every round agrees on the sign and the median exceeds the
  control.
- PostgreSQL 18 in Docker on a 4 vCPU cloud VM, `fsync=off`, pinned to one CPU; the client pinned to
  two others and connected to the container's address. .NET 10.
- The harness is not in the repository: the join benchmark project of note 0025 was not on `main`.
- Shapes: `long` keys and one owner; `uuid` keys; `many` owners with two links each; composite keys
  that share a tenant column (`tenant` in the tables).

## The flush as built

The branch at `257ebba`, after review. In one round of `long` deletes of 2 rows a `main` run was an
outlier, which widens that row's ranges; its verdict is that of the other five.

| Shape | Op | Rows | main P50 (us) | branch P50 (us) | Difference | Per round | Control | Control per round | main B | branch B | Verdict |
|---|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| guid | delete | 8 | 392.4 | 350.8 | -10.5% | -14.3% to -9.4% | +0.6% | -1.9% to +3.5% | 9,816 | 5,264 | faster |
| long | delete | 1 | 139.2 | 140.7 | +0.7% | -7.2% to +2.5% | +1.1% | -2.6% to +5.8% | 2,816 | 2,792 | not distinguishable |
| long | delete | 2 | 215.8 | 216.1 | +0.7% | -62.8% to +2.3% | +0.9% | -75.1% to +6.7% | 4,896 | 4,872 | not distinguishable |
| long | delete | 5 | 297.9 | 299.9 | +0.9% | -4.4% to +1.6% | +0.0% | -2.5% to +4.6% | 7,416 | 7,392 | not distinguishable |
| long | delete | 10 | 448.7 | 350.7 | -21.9% | -26.3% to -20.5% | +0.8% | -1.8% to +3.0% | 11,784 | 6,088 | faster |
| long | delete | 100 | 3,104.1 | 513.4 | -83.4% | -84.7% to -83.1% | -0.4% | -11.7% to +5.4% | 87,208 | 21,776 | faster |
| long | delete | 1000 | 28,372.0 | 1,864.2 | -93.5% | -93.7% to -93.4% | -1.0% | -3.3% to +4.6% | 808,816 | 153,088 | faster |
| many | delete | 8 | 396.2 | 352.7 | -10.9% | -15.5% to -10.4% | +0.4% | -1.4% to +2.6% | 10,688 | 6,264 | faster |
| tenant | delete | 8 | 422.5 | 388.3 | -8.0% | -14.3% to -7.8% | +0.4% | -1.7% to +3.8% | 12,064 | 6,472 | faster |
| guid | insert | 10 | 274.4 | 207.2 | -24.6% | -28.2% to -21.2% | +3.2% | -3.9% to +8.4% | 12,920 | 7,296 | faster |
| long | insert | 1 | 153.4 | 153.1 | -0.3% | -2.2% to +2.0% | +3.6% | -7.0% to +6.8% | 3,344 | 3,320 | not distinguishable |
| long | insert | 2 | 145.9 | 146.5 | +0.3% | -3.7% to +2.5% | -1.8% | -4.3% to +4.7% | 4,200 | 4,176 | not distinguishable |
| long | insert | 5 | 188.5 | 188.1 | -0.2% | -4.2% to +0.4% | -1.2% | -2.2% to +4.0% | 7,024 | 7,000 | not distinguishable |
| long | insert | 10 | 261.0 | 197.1 | -25.1% | -27.1% to -20.5% | +2.5% | -5.5% to +6.6% | 12,096 | 6,632 | faster |
| long | insert | 100 | 1,328.8 | 437.4 | -66.9% | -69.1% to -64.5% | +1.8% | -2.6% to +3.4% | 98,832 | 33,632 | faster |
| long | insert | 1000 | 11,198.7 | 2,367.6 | -78.9% | -80.7% to -77.9% | +0.7% | -1.1% to +2.8% | 932,072 | 276,480 | faster |
| many | insert | 10 | 265.1 | 200.6 | -24.4% | -28.2% to -21.5% | +3.7% | -3.9% to +6.9% | 13,424 | 7,960 | faster |
| tenant | insert | 10 | 285.1 | 214.7 | -24.7% | -28.6% to -20.0% | +1.5% | -2.9% to +5.7% | 15,296 | 8,264 | faster |
| flat | update | 1 | 171.8 | 171.7 | -0.1% | -10.7% to +4.5% | +0.4% | -19.2% to +18.5% | 1,968 | 1,968 | not distinguishable |
| flat | update | 5 | 403.1 | 405.3 | +0.3% | -1.0% to +0.5% | +0.8% | -3.7% to +3.9% | 6,920 | 6,920 | not distinguishable |

## Connections the application supplies

Every flush on a new `NpgsqlConnection` and its transaction, as an application with one of each for
a unit of work does. Such a connection is asked about arrays only from 50 links
(`JoinArrayThresholds.WorthAsking`), and each one is asked again.

| Shape | Op | Rows | main P50 (us) | branch P50 (us) | Difference | Per round | Control | Control per round | main B | branch B | Verdict |
|---|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| long | delete | 8 | 473.3 | 476.4 | +0.7% | -4.3% to +2.0% | +2.5% | -4.4% to +5.2% | 9,448 | 9,424 | not distinguishable |
| long | delete | 50 | 1,625.1 | 556.5 | -65.7% | -67.3% to -64.7% | +1.4% | -2.9% to +6.5% | 44,856 | 20,720 | faster |
| long | delete | 100 | 3,086.9 | 543.7 | -82.5% | -83.1% to -81.4% | +1.4% | -5.5% to +9.2% | 86,736 | 29,240 | faster |
| long | insert | 10 | 268.0 | 271.4 | +1.6% | -3.1% to +7.8% | +4.4% | -4.6% to +7.1% | 12,552 | 12,528 | not distinguishable |
| long | insert | 50 | 783.7 | 401.5 | -48.8% | -55.3% to -44.1% | +3.1% | -4.4% to +7.7% | 50,384 | 25,816 | faster |

An earlier build asked at every size. Its cold reviewer measured 8 deletes at 544 to 571 us on a new
connection each time, against 454 to 492 us with grouping off.

## Insert threshold

Measured with a build that groups inserts from 2 links, so that every size below is one statement.

| Shape | Op | Rows | main P50 (us) | grouped P50 (us) | Difference | Per round | Control | Control per round | main B | grouped B | Verdict |
|---|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| guid | insert | 10 | 263.3 | 202.3 | -23.4% | -28.6% to -20.3% | +0.2% | -7.0% to +6.3% | 12,920 | 7,384 | faster |
| guid | insert | 20 | 401.9 | 250.8 | -36.8% | -45.1% to -26.8% | -3.0% | -19.7% to +5.5% | 24,016 | 11,952 | faster |
| guid | insert | 50 | 777.9 | 359.0 | -53.1% | -57.9% to -48.1% | +2.3% | -7.1% to +9.6% | 54,176 | 21,816 | faster |
| guid | insert | 100 | 1,353.1 | 489.1 | -63.8% | -65.9% to -62.4% | -1.0% | -5.0% to +3.1% | 108,056 | 42,416 | faster |
| long | insert | 10 | 288.8 | 238.0 | -17.2% | -23.9% to -8.7% | -1.8% | -13.3% to +21.6% | 12,144 | 6,770 | faster |
| long | insert | 20 | 362.6 | 198.0 | -45.3% | -47.7% to -39.4% | +0.2% | -5.6% to +5.8% | 22,184 | 10,440 | faster |
| long | insert | 50 | 785.5 | 322.3 | -57.7% | -63.2% to -52.4% | -1.9% | -10.9% to +8.0% | 49,928 | 18,368 | faster |
| long | insert | 100 | 1,322.8 | 440.2 | -66.9% | -67.9% to -63.9% | -1.6% | -5.0% to +7.1% | 98,832 | 34,792 | faster |
| many | insert | 10 | 253.2 | 197.1 | -22.4% | -23.6% to -16.4% | +0.5% | -7.0% to +5.1% | 13,424 | 8,048 | faster |
| many | insert | 20 | 373.9 | 207.8 | -44.3% | -45.1% to -40.1% | -0.4% | -4.3% to +3.6% | 25,304 | 13,560 | faster |
| many | insert | 50 | 768.2 | 335.4 | -55.7% | -61.6% to -52.4% | +1.6% | -9.0% to +7.1% | 59,080 | 27,520 | faster |
| many | insert | 100 | 1,349.5 | 464.4 | -65.4% | -68.0% to -63.3% | -1.2% | -4.2% to +4.7% | 116,656 | 52,616 | faster |
| tenant | insert | 10 | 271.1 | 225.6 | -16.5% | -22.2% to -9.2% | -1.6% | -5.8% to +0.8% | 15,296 | 8,352 | faster |
| tenant | insert | 20 | 392.8 | 235.8 | -40.0% | -42.4% to -34.4% | +0.8% | -6.2% to +2.9% | 28,584 | 13,272 | faster |
| tenant | insert | 50 | 827.2 | 368.6 | -55.9% | -59.6% to -49.6% | +4.3% | -8.3% to +8.3% | 65,928 | 24,800 | faster |
| tenant | insert | 100 | 1,444.5 | 483.3 | -66.6% | -68.3% to -64.3% | -0.1% | -4.5% to +4.2% | 130,832 | 47,224 | faster |

## Delete threshold

At 5 and 6 rows, with a build that grouped deletes from 5:

| Shape | Op | Rows | main P50 (us) | branch P50 (us) | Difference | Per round | Control | Control per round | main B | branch B | Verdict |
|---|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| guid | delete | 5 | 286.5 | 333.4 | +14.5% | +8.2% to +23.7% | +1.2% | -7.0% to +12.2% | 7,608 | 5,160 | slower |
| long | delete | 5 | 291.1 | 325.2 | +11.7% | +7.4% to +13.8% | +1.9% | -1.7% to +6.8% | 7,416 | 5,048 | slower |
| many | delete | 6 | 326.7 | 332.8 | +3.6% | -1.9% to +6.2% | -2.3% | -7.7% to +8.2% | 8,800 | 5,680 | not distinguishable |
| tenant | delete | 5 | 303.5 | 369.0 | +17.0% | +13.7% to +22.7% | -0.7% | -8.6% to +14.2% | 8,976 | 6,040 | slower |

At 6, 7 and 8 rows, on the same build:

| Shape | Op | Rows | main P50 (us) | branch P50 (us) | Difference | Per round | Control | Control per round | main B | branch B | Verdict |
|---|---|---:|---:|---:|---:|---|---:|---|---:|---:|---|
| guid | delete | 6 | 327.5 | 336.3 | +2.1% | -0.9% to +5.4% | +0.5% | -1.6% to +6.8% | 8,381 | 5,176 | not distinguishable |
| guid | delete | 7 | 353.1 | 333.9 | -5.7% | -7.9% to -1.6% | +0.7% | -6.2% to +9.1% | 9,040 | 5,144 | faster |
| guid | delete | 8 | 382.5 | 338.0 | -12.0% | -15.2% to -10.6% | +0.6% | -3.2% to +4.6% | 9,816 | 5,264 | faster |
| long | delete | 6 | 393.1 | 392.6 | +1.3% | -2.6% to +4.5% | -1.6% | -4.0% to +9.9% | 8,600 | 5,527 | not distinguishable |
| long | delete | 7 | 348.3 | 329.9 | -5.5% | -7.8% to -2.2% | +0.8% | -2.1% to +6.7% | 8,776 | 4,992 | faster |
| long | delete | 8 | 377.2 | 329.2 | -12.2% | -15.5% to -9.9% | +1.2% | -2.0% to +5.3% | 9,504 | 5,080 | faster |
| tenant | delete | 6 | 346.9 | 366.9 | +4.9% | +4.5% to +8.7% | +0.1% | -6.1% to +6.4% | 10,048 | 6,128 | slower |
| tenant | delete | 7 | 382.7 | 371.3 | -2.9% | -7.1% to +2.2% | +0.6% | -6.0% to +7.0% | 11,016 | 6,264 | not distinguishable |
| tenant | delete | 8 | 413.8 | 378.2 | -9.3% | -12.5% to -6.7% | +0.8% | -4.4% to +3.2% | 12,064 | 6,472 | faster |

## 100,000 links

Measured on the build before review. One flush, one owner, `long` keys, 3 iterations, one run each (not an ABBA comparison).

| Operation | main | branch | main allocated | branch allocated |
|---|---:|---:|---:|---:|
| insert | 1.19 s | 208 ms | 94 MB | 29 MB |
| delete | 2.89 s | 153 ms | 91 MB | 18 MB |
