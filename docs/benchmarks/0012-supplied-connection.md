# Benchmark 0012: the owned session after the supplied-connection split

ADR-0018 (Decision 6). The question: does splitting `SessionConnection` into `OwnedConnection` and
`SuppliedConnection` cost an owned session anything?

Written on 2026-12-08. **Development notes, not a public claim.**

## By construction

`OpenFor`, `OpenForAsync`, `CreateCommand` and `CreateBatch` have the same bodies as on `main`
(`git diff` of the moved file shows only the class header, the constructor, `Created()` and the
release members). What changed on an owned session's path:

- one virtual call to create the connection, which replaces the direct `DbDataSource.CreateConnection()`;
- two virtual calls on the shared `OwnedBySession.Instance` at construction (`Connect`, `InitialTransaction`);
- one virtual `Dispose` or `DisposeAsync` of the connection;
- one null check of the user-transaction slot per `BeginTransaction`, and one interface dispatch per
  failure (`FailedInside`) and per dispose of a `SessionTransaction`.

No allocation was added: `OwnedBySession` is a singleton and one `OwnedConnection` replaces one
`SessionConnection`. Members that became virtual (abstract): `Dispose`, `DisposeAsync` and
`CreateConnection` of `SessionConnection`.

## Measured

`scripts/run-benchmarks-cloud.sh` needs a signed-in `sbx`, which this sandbox does not have, so the
fallback ran: `scripts/run-benchmarks.sh` on both refs in one session, alternating, three rounds each
(rounds decided before the first run; all six are reported, none repeated):

```
scripts/run-benchmarks.sh --filter '*GetById*Torpor*' '*LoadModifyFlush*Torpor*' --launchCount 1 --job short
```

`main` is `aeac2fb` (the branch's base), the branch is `7986576` (slice 4, the source as measured; later commits only rename and document). Docker
`postgres:17-alpine`, 2 CPUs, 2 GB. The job is shorter than the ADR's `--launchCount 3` (3 iterations,
1 launch), so each row is noisy; two review agents were reading the repository during rounds 1 and 2.

| Round | Side | GetById mean | LoadModifyFlush mean | Allocated (GetById / LoadModifyFlush) |
|---|---|---|---|---|
| 1 | main | 125.4 us | 289.2 us | 5.09 KB / 7.51 KB |
| 1 | branch | 118.2 us | 279.7 us | 5.09 KB / 7.51 KB |
| 2 | main | 111.9 us | 242.9 us | 5.09 KB / 7.51 KB |
| 2 | branch | 119.7 us | 219.4 us | 5.09 KB / 7.51 KB |
| 3 | main | 100.3 us | 241.0 us | 5.09 KB / 7.51 KB |
| 3 | branch | 136.1 us | 307.8 us | 5.09 KB / 7.51 KB |

- **Allocations:** identical on every row (5.09 KB per `Get`, 7.51 KB per load-modify-flush).
- **Time:** `main` alone moves from 100.3 to 125.4 us (25%) and from 241.0 to 289.2 us across rounds;
  the branch moves from 118.2 to 136.1 us and from 219.4 to 307.8 us. The two sides overlap in every
  column and the sign of the difference changes between rounds, so no regression and no improvement
  can be claimed from this run. Per the benchmark lessons: noise is larger than the effect the split
  could have, and the claim is "allocations identical, time not distinguishable here", not "none".
  A run with `--launchCount 3` on the cloud sandbox remains the proper gate.
