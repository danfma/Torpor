# REPORT: ADR-0018 implementation, branch `feat/provided-connection`

All commits are pushed to `origin/feat/provided-connection` (tip `2632660`). Nothing was pushed to `main`, no PR opened.

## Commits (after the ADR commit `7296211` from stage 1)
- `6a54f50` refactor(sessions): `SessionConnection` abstract (`Torpor.Sessions.Connections`, with `OpenReaderGuard`) + `OwnedConnection`; `SessionOwnership`; `IUserTransaction`; renames `UserTransactionOnFailure`, `InUserTransaction`; generalized discard message.
- `4005e72` feat(sessions): `SessionFactory.WithOptions()`, `SessionBuilder`, `SuppliedConnection`, `SuppliedTransaction`, validation (T1-T7, T12-T14).
- `6ca579d` test(sessions): T8-T11, T15-T22.
- `7986576` test(npgsql): PostgreSQL scenarios (JIT + AOT) and `RowSecurityFixture` extraction.
- `ec9efd4`, `c5029bc`, `2632660`: docs (spec 4.2, README, benchmark 0012, ADR status and Amendments) and review fixes. (`ec9efd4` is typed `docs` although it also holds review-driven renames in `src`.)
No commit uses `!`: nothing public changed or was removed (public surface only grew).

## Per item, with the red evidence
Red for tests of the new API = compile error `CS1061: 'SessionFactory' does not contain a definition for 'WithOptions'` (slice 2 tests written before the API). For the behaviour tests, red = the mutation check (script `~/scripts/mutate.py`: applies the mutation, asserts the build has 0 errors, runs the filter, restores). One first attempt per mutation that did not compile (unused-parameter, unreachable code) was reworked until the build was clean.
- Slice 1 (T23): whole suite green untouched except `new OwnedConnection(...)` and `using`/rename changes. Cost on the owned path: `OpenFor`/`OpenForAsync`/`CreateCommand`/`CreateBatch` have unchanged bodies (diff); new virtuals listed in the commit message and `docs/benchmarks/0012-supplied-connection.md`.
- T1 (`AConnectionWithoutItsTransactionIsRefused`, `ATransactionWithoutItsConnectionIsRefused`, `BothOrNeitherIsCheckedBeforeRouting`): mutation "drop the check" -> 2 failed.
- T2 (`RoutingRefuses...`, Torpor.Tests): mutation "routing check after resolving the route" -> `RoutingRefusesASuppliedConnectionForATenantWithoutResolvingTheRoute` failed.
- T3 (`TheColumnModel...`): mutation "skip the policy" -> 2 failed.
- T4/T5/T6: dropping each check -> `AConnectionOfAnotherDriverIsRefused`; `AClosedConnectionIsRefusedAndNeverOpened`; `ATransactionOfAnotherConnectionIsRefused` + `ATransactionWithNoConnectionIsRefused` failed.
- T7 (`ABuilderWithNeitherOpensAnOwnedSession`, `OneBuilderOpensTwoWorkingSessions`, `TheLastTenantCallWins`): neither-branch disabled -> failed.
- T12 (`BeginTransactionIsRefused...`): `RefuseBegin` no-op -> 2 failed. T13 (`DisposeAfter...`, `DisposeWithPendingChangesWritesNothing`): `SuppliedConnection` releases like owned -> 3 failed. T14 (`DisposeWhileAFlushExecutesIsRefused`): pin, no mutation.
- T8/T9/T10/T11 (`SuppliedSessionFlushTests`): all green on first run (slice 2 already did it); mutation "SuppliedConnection without the transaction" -> 10 of 10 failed; "empty user-transaction slot" -> the two T10 tests failed.
- T15-T18 (`SuppliedSessionFailureTests`): `FailedInside` no-op -> 12 failed (all four, plus T21/T22 flush paths). T19: discard on a client-side prepare failure -> `AClientSideFailureOfAReadLeavesTheSessionUsable` failed. T20-T22: pins; mutation "enlist with Transaction = null" -> the T20 and T21 tests failed. Added in review: `ANativeStatementWhoseDriverCallFailsDiscardsTheSession` (mutation: `UserTransactionOnFailure` no longer notifies -> failed, with 3 others), `DisposeAfterACancellationDuringTheFlush...`, `AnOwnedSessionRefusesASecondBeginBeforeItLooksAtTheCancellationToken` (mutation: swap the order -> failed).
- PostgreSQL scenarios 1-4 (`SuppliedConnectionScenarios`: commit, rollback, discarded-then-COMMIT-commits-nothing (P6) and clean rollback, Torpor disposes first, application ends first), sync and async, JIT (`ContainerSuppliedConnectionScenarios`) and Native AOT (`EnvironmentSuppliedConnectionScenarios`), RLS fixture reused (`RowSecurityFixture`, outbox table added to the DDL and grants). Mutations against PostgreSQL: dispose releases like owned -> 3 failed; enlist null -> scenario 4 failed (Npgsql still runs a null-transaction command inside the active transaction, P4, so only the ended-transaction scenario detects it). One first-run failure was my own test (count over shared tables), fixed to count by id.
- Documentation: spec 4.2, README paragraph, ISession/SessionBuilder XML docs, `DatabaseProvider` remarks (driver contract), ADR-0006/0013 headers, ADR-0018 status and *Amendments*, `docs/benchmarks/0012-supplied-connection.md`.

## Reviews
- `architecture-reviewer` on the ADR (stage 1, from handover): approved with reservations, folded in. On the code: **approved with reservations**; fixed: namespace placement (`TenantSelection` to `MultiTenancy`, `SuppliedConnectionRules` to `Connections`), shared begin message, XML docs of the user transaction; recorded: owned-path change in `BeginTransactionAsync` ordering (Amendment 5, now pinned by a test).
- `backend-reviewer`: **approved with reservations**; fixed: `default(TenantIdentifier)` in `TenantSelection`, strategy names (`OwnedBySession`, `SuppliedByApplication`), throw inside ternary, member order, stale XML docs. Left: `IsConnectionOf` exact-type comparison and one probe connection per supplied open (as the ADR decided).
- `blind-reviewer`, two rounds (ranges `aeac2fb..ec9efd4`, `aeac2fb..c5029bc`): both **approved with reservations**, no rejection. Fixed what was right: transaction message for a completed transaction, cancelled-mid-flush test, identity-map hit assertion in the PostgreSQL scenario, failure-outcome wording (aborted vs partial flush) in builder/ISession/spec/ADR, connection remarks moved to the strategies, `UnreachableException`, ADR names. **Left open (reported by the second round):** the ADR body still uses `RollbackOnlyOnFailure`/`MarkRollbackOnly` as names of the pre-change code and ADR-0006's body still mentions them (renames are in Decision 6; not rewritten); no fake test for a criteria/lazy-load/collection-initialize driver failure inside a supplied transaction (they share `UserTransactionOnFailure` with the covered `Get` and native statement); `IsConnectionOf` is not memoized and its error message now mentions wrapped connections. A third round was not run, because round two did not reject.

## Final verification (on `2632660`, exact results)
- `dotnet csharpier check .`: exit 0.
- `dotnet build Torpor.slnx -c Release --no-incremental`: exit 0, 0 warnings, 0 errors.
- `dotnet test --solution Torpor.slnx -c Release`: exit 0; total 3871, failed 0, succeeded 3516, skipped 355 (skips were already present before the change: 343 on the baseline run).
- `dotnet pack Torpor.slnx -c Release --no-build -o ~/pack`: exit 0.
- `scripts/test-npgsql-aot.sh`: exit 0; 361 tests, 0 failed; `IL####` warnings: 0 (grep of the log).
- The pre-commit hook ran the AOT suite for each commit that touched `src`/`tests` and passed each time.

## Not done / not verified
- **Cloud benchmark gate**: `sbx` is missing, so `run-benchmarks-cloud.sh` was not run. Fallback: `run-benchmarks.sh` on `aeac2fb` and the branch (3 alternating rounds, `--job short --launchCount 1`, Torpor rows only, a shorter job than the ADR's `--launchCount 3`; two review agents were active during rounds 1-2). Allocations identical (5.09 KB GetById, 7.51 KB LoadModifyFlush); time not distinguishable from noise (main alone varied 100-125 us). Written in `docs/benchmarks/0012-supplied-connection.md`; a proper run remains pending.
- **Sample (slice 6) skipped**: it needs a registration in the existing walkthrough list and hosting is out of scope (Amendment 7). AOT coverage comes from the scenarios.
- Hosting (`AddTorpor`) unchanged. `xmin`, composite keys and stateless session untouched.
- Not verified: other databases or driver versions than PostgreSQL 18 / Npgsql 11 (the fake's "transaction already completed" check at the `Transaction` setter is confirmed only by scenario 4 against Npgsql 11).
- The slice-1 refactor commit message lists the new virtual members; the ADR's amendments list the review-driven deviations.
