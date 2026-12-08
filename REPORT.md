# REPORT: optimistic concurrency by PostgreSQL's `xmin` (ADR-0015), Step 2 (implementation)

Branch `feat/xmin-concurrency`. Everything below is pushed to `origin/feat/xmin-concurrency` (11 commits ahead of `origin/main` as cut at 5213274). Nothing was pushed to `main`, no PR was opened, nothing was force-pushed. `tasks/todo.md` and `graft/` were not committed.

## Commits (all pushed; each passed the pre-commit hook, i.e. `scripts/test-npgsql-aot.sh`, except the docs-only ones, which the hook skipped)

| Commit | Slice |
|---|---|
| 5d45b3c | (Step 1) ADR-0015 design |
| 4dfe837 | 1. `test(reference)`: NHibernate's generated version |
| 10a36aa | 2. `feat(mapping)!`: `VersionGeneration`, `VersionMapping<T>`, TORP0045-0047 |
| 293044d | 3. `feat(sql)!`: shape, statements, dialect |
| fa9c09e | 4. `feat(sessions)!`: read the returned version in the write pipeline |
| 94159b4 | 5. `feat(mapping)!`: emit the generated version, test domain, fakes, fake-database tests |
| 6aa9c5b | 6. `test(npgsql)`: PostgreSQL scenarios under JIT and Native AOT |
| 3d4e80a | 7. `feat(samples)`: the sample's `Customer` maps `xmin` |
| a7f63da | 8. `docs`: ADR amendments, benchmark note |
| 5cb6867, bfb7ea4 | review fixes |

Slice 1 was written by a delegated subagent in a throwaway worktree (one file), which I copied in; the other slices are mine.

## What was done, with test names and evidence

**Honest note on "tests first".** Slice 3 (shape, syntax, dialect): the tests were written and failed to *compile* (`versionGenerated`, `IsVersionGenerated`, `Returning` did not exist) before any implementation. For slices 2, 4, 5 and 6 I wrote the tests together with or just after the implementation, so there is no separate red run for them. The red evidence for those slices is **mutation evidence**: each rule was reverted, the build was checked to have 0 errors (`~/scripts/mutate.py` refuses a mutation whose build fails or whose text did not change), and the named tests failed. Several of my first mutations were invalid (they did not compile, or did not change behaviour) and were redone; only valid results are listed.

1. **NHibernate reference** (`GeneratedVersionReference`, 6 tests, 68/68 of that project pass against PostgreSQL 18): insert omits `xmin` and is followed by a SELECT; update predicate `WHERE id = ? AND xmin = ?` followed by a SELECT; insert and update in one transaction keep the same xmin; stale update and stale delete throw `StaleObjectStateException`; a `uint` member fails (`Invalid Cast`). Deviation from the brief: the failure message does not name `UInt32`, so the test asserts `Invalid Cast`; the connection string is read by reflection from `ReferenceDatabase`.
2. **Mapping DSL and diagnostics** (`GeneratedVersionMappingTests`, `VersionMappingTests`). `VersionGeneration`, `VersionMapping<T>`, TORP0045/0046/0047, TORP0038 hint, TORP0013 for a repeated `Generated`. Mutations that failed the tests: removing the TORP0045 check (6 tests), the TORP0046 check (6), TORP0047 (2), TORP0013 (1), removing the "already diagnosed" exemption (8).
3. **Shape, statements, dialect** (`EntityShapeTests`, `EntityStatementSyntaxTests`, `SyntaxFactoryTests`, `PublicSyntaxContractTests`). Mutations failed the tests: insert keeping the version column (6 tests), update setting a next version (4), the dialect rendering no `RETURNING` (10).
4. **Pipeline** (`VersionReadingTests`, `WriteExecutionFactoryTests`, `EntityColumnResolverTests`, `GeneratedVersionTrackerTests`). Mutations failed the tests: no `NextResult` in the sync read (6) and the async read (6), no `DiscardApplied` in autocommit (8) and in the atomic batch (8), `HasAffectedRowChecks` counting returning inserts (8), factory ignoring `ReadsVersions` (14), the plain execution reading (2), `VerifyAffected` after the version (4), the slot-emptying on accept (2) and reject (2), the pre-check before settling (4).
5. **Emission and fake-database tests** (`GeneratedVersionMappingTests`, `SessionGeneratedVersionTests`, 40 fake tests sync and async). Mutations failed the tests: insert binding the version (1), `uint` instead of `int` (2 generator tests, 6 fake tests), non-empty `AdvanceVersion` (1), a criteria column for the version (1), missing `versionGenerated: true` (1), storing the value before acceptance (2: `AStaleUpdateInTheImplicitTransactionRollsBackTheWholeFlush`), skipping `NextResult` (2 fake tests), insert keeping the version (2).
6. **PostgreSQL scenarios** (`RowVersionScenarios`, 12 scenarios x sync/async = 24 tests; `ContainerRowVersionScenarios` under JIT, `EnvironmentRowVersionScenarios` under Native AOT): two sessions racing (sequential, and an overlapping race where the second flush blocks on the first's row lock), a row touched by raw SQL (update and delete), value equals `SELECT xmin` after insert and each update, insert and update in one transaction, parent and children in one atomic batch, orphan child touched by raw SQL, cascaded delete, tenant-scoped entity and a cross-tenant delete, `Get` after a stale failure, native SQL with `t.*, t.xmin` and `SELECT *`. All 24 passed on the first real run under JIT; under Native AOT the 317-test suite passed. Mutations on real PostgreSQL (JIT) failed the tests: dropping the `xmin` predicate (16 failures), dropping `RETURNING` from the update (12), binding `uint` (20).
7. **Sample**: `Customer` maps `xmin` (no DDL change). The walkthrough gained `RenameCustomer` and `VerifyRenamedCustomer`; both ran under Native AOT against PostgreSQL ("Renamed the first customer: its row version moved and the flush read it back"). Fixtures that hydrate or insert a customer carry `xmin` / scripted versions. `AnUnversionedEntityThatAffectsNoRowStaysSilent` used the customer as its unversioned entity and now uses `Page`.
8. **Docs**: ADR-0015 status set to implemented plus "Amendments from the implementation"; `docs/benchmarks/0009-generated-version-unmeasured.md`; `docs/specification.md` points to the ADR. `plans/` was not edited.

## Decisions recorded as ADR amendments (evidence in the ADR)

1. A cascaded delete with a touched child fails with PostgreSQL's FK error (23503), not `StaleObjectStateException`, because the server stops the batch before Torpor reads row counts (observed). The orphan-delete variant is stale. Nothing is deleted either way.
2. `uint?` is not a TORP0045 case (`Version<T>` is `struct`-constrained; a `uint?` field is the existing startup `Verify()` mismatch). Not tested.
3. The execution tests use a stub tracker, not a hand-written persistence; the tracker is tested separately (`GeneratedVersionTrackerTests`) and through generated code.
4-7. Detail on the stale-exception filter, the shared mapping file, TORP0045's temporary parameter, the sample.
8. The pending version slots are `uint?`, emptied on accept and reject, checked before settling; a missing one is an error.
9. **The ADR number 0015 collides with `0015-dto-projection-runtime-shape.md` on `origin/main`** (added after this branch was cut). Whoever merges must renumber one; I did not, because ADR-0015 is cited in many code comments and commit messages.

## The counter path (`Version<int|long>`): how I know it did not change

- Same SQL: the existing golden statements of `EntityStatementSyntaxTests` and the sample's fake-database tests pass unchanged (SessionVersioningTests: update/delete statements and parameters are the same strings).
- Same execute calls: `SessionGeneratedVersionTests.ACounterVersionedAndAnUnversionedFlushNeverReadAReturnedVersion` and `VersionReadingTests.ThePlainExecutionNeverReadsAReturnedVersion` count `ExecuteReader` vs `ExecuteNonQuery` on writes (0 readers); mutation "plain execution reads" failed them.
- Cost: **not measured.** The `load-modify-flush --compare main` benchmark was not run. By reading the code: one property read per flush (`HasGeneratedVersions`), one bool branch per execution, a larger struct per recorded batch write, and no new allocation or state machine on the plain path (an architecture-review finding about an extra async state machine in `AtomicBatch` was fixed). Recorded in `docs/benchmarks/0009-generated-version-unmeasured.md`. Once any generated-version type is tracked in a session, every flush of that session uses the reading executions (decided per session, not per flush); counter writes there still use `ExecuteNonQuery`.

## Review verdicts

- `backend-reviewer`, round 1: APPROVED WITH RESERVATIONS. Fixed: `GeneratedFlag` position, named generation constants, `BatchWriteChecks` one style. Left: duplicated `VerifyReturnedOrDiscard` / `VerifyReturned` (a delegate would allocate on the plain atomic path), mutable locals in `AutocommitStatement` (one state machine per call), `Customer.RowVersion` as bare `uint` (the ADR fixes `uint`), `ReadReturned*` mutation preference. Its uncertain finding about stale slots led to the nullable slots.
- `architecture-reviewer`: APPROVED WITH RESERVATIONS. Fixed: the extra async state machine on `AtomicBatch.Instance`, silent stale slot risk (nullable, emptied, checked), `ReturnedVersion` moved to its own value object, `BatchWriteChecks` style. Left as recorded debt in the ADR (Open questions 5 and 6): the bool-in-fifteen-places version policy, PostgreSQL rules spread over three generator places, the slots living in `EntityTracker` instead of `EntityEntryTable`.
- `blind-reviewer`, round 1 (4dfe837..a7f63da): APPROVED WITH RESERVATIONS (it verified a clean copy: 3170 tests passed, AOT 317/317, no IL diagnostics). Reservations: the worktree was being edited during its review (my fixes), ADR number collision (recorded), benchmark unmeasured (recorded), reader dispose hiding the original failure (fixed in the single-command path), `ReadVersions` two styles (fixed), stale comment in `WriteBindUpdate` and the property overload's doc (fixed), TORP0046 location is the mapping class name (left: same as the existing duplicate-column diagnostic).
- `blind-reviewer`, round 2 (4dfe837..5cb6867): APPROVED WITH RESERVATIONS (clean build, 3182 passed, 24 scenarios, AOT 317/317, no IL). Reservations fixed in bfb7ea4: `AcceptWrites` could throw half-way after the commit (now checked per type before settling; a cross-type caveat is documented), batch readers' dispose could hide the read failure (same pattern as the single command), the stale `specification.md`. Left: the overlapping-race wait polls `pg_stat_activity` globally (documented why no other scenario can wait on a `boards` row lock), the ADR number collision, the unmeasured benchmark, and the per-session choice of the reading executions (documented). **No third blind round was run after bfb7ea4.**
- `backend-reviewer`, round 2 (5cb6867): APPROVED WITH RESERVATIONS. Left: `ReturnedVersion` has a public positional constructor (an internal result struct, not a domain value object), the repeated `index < (_writes?.Count ?? 0)` in `BatchWriteChecks`, mutable locals in `ReturnedVersion`/`AtomicBatch` forced by try scope, a long inline message. Not re-reviewed after bfb7ea4.

## Final verification (HEAD bfb7ea4, run in this order)

- `dotnet csharpier check .`: exit 0.
- `dotnet build Torpor.slnx -c Release --no-incremental`: exit 0; 0 warnings, 0 errors.
- `dotnet test --solution Torpor.slnx -c Release`: summary `total: 3497, failed: 0, succeeded: 3184, skipped: 313` (the 313 skipped are the `Torpor.Npgsql.AotTests` scenarios, which only run as the native binary). I read the summary; I did not capture the process exit code.
- `dotnet pack Torpor.slnx -c Release --no-build -o ~/pack`: exit 0 (Torpor, Torpor.Domain, Torpor.Hosting, Torpor.Npgsql `.nupkg`/`.snupkg`).
- `scripts/test-npgsql-aot.sh`: exit 0, 317 native scenarios passed, 0 failed, `IL####` warnings: 0 (counted twice, in two runs).

## Not done or not verified

- The benchmark (`--compare main`) was not run; the cost claim above is reading, not measurement.
- No test for: a `uint?` field under `Version<uint>`; REPEATABLE READ / SERIALIZABLE (SQLSTATE 40001, documented only); a rolled-back user transaction after an accepted flush (documented only); the reader-dispose-failure paths of the batch and single-command reads; TORP0046's source location.
- A cascaded delete with a touched child is pinned as a PostgreSQL FK error (amendment 1); the same claim for a counter version is reasoned, not tested.
- The ADR number collision with `origin/main` is unresolved.
- A third blind review round after bfb7ea4 and a backend/architecture re-review of bfb7ea4 were not run.
