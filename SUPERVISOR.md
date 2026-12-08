# Supervisor log

## 2026-12-08 — feat/schema-qualified-tables (brief w5) — PR #50, MERGED as 5213274

**ACTION: tell the FluxoEscolar peer that schema-qualified tables are on main.**

- Worker: agent.exit 0, REPORT.md present, all three items (A, D, E) delivered. `origin/main` (5449628) merged in cleanly, no conflicts.
- What I ran on the merged branch (final numbers after my commits):
  - `csharpier check`: clean (792 files).
  - Release build: 0 warnings, 0 errors.
  - `dotnet test`: 3250 total, 0 failed, 2961 succeeded, 289 skipped (AOT environment scenarios).
  - `dotnet pack`: ok.
  - AOT script: 293/293, exit 0, 0 `IL####` warnings.
  - CI: `build`, `npgsql-aot` and `aot-spikes` all green.
- Mutation re-run: with the PostgreSQL dialect writing only the table part, more than 30 tests failed (dialect and syntax rendering, `SchemaScenarios`, session tests, RLS scenarios). Reverted afterwards.
- The Ordering sample is untouched, so no walkthrough check was dropped.
- Reviews: backend, architecture and blind (round 1) all returned APROVADO COM RESSALVAS.
- My commits on the branch:
  - 4d51952: ADR-0002/0013 text on how Schema(...) meets schema routing; CONTRIBUTING moved to PostgreSQL 18; run-benchmarks.sh keeps 17 with the reason in a comment.
  - efec239: scenario `ASchemaQualifiedTableIsSharedByEveryTenantRoute` (JIT and AOT), plus doc and blank-line nits. Written by a Sonnet subagent; red seen, then green.
- No plan in plans/ covers this pilot item, so no phase summary line was written.
- Reservations (in the PR body):
  - Each dialect duplicates `WriteTable`; a third-party `ISqlDialect` writing only `TableName.Name` compiles and silently drops the schema. Suggested fix: `SqlTextWriter.WriteTable(TableName)` or `ISqlDialect.Write(TableName, …)`.
  - `TableName.ToString()` and the generator's `MappedTable.Display` show `Schema("a")+Table("b")` and `Table("a.b")` the same way, as `a.b`, and no test ties the two together.
  - `MappingReader` tracks `Schema` with `_schema` plus `_schemaDeclared`, where `Table` uses a list.
  - The uuidv7 scenario skips silently below PostgreSQL 18.
  - The benchmarks stay on PostgreSQL 17 while the test suites run on 18.
- Open questions for the owner:
  1. Under schema-per-tenant routing, an entity mapped with Schema(...) bypasses the route's search_path and is shared by every tenant. This is pinned by a scenario and matches Hibernate, but a stray Schema(...) on a per-tenant table breaks isolation silently. Should routing refuse it (for example, a route that declares itself schema-routed and a factory that rejects qualified non-global shapes, or Schema(...) only on global mappings via TORP0043's split), or keep it as the shared-table mechanism?
  2. Should a default schema be set per assembly or per factory (NHibernate `default_schema`)? Not decided.
  3. When should the benchmarks move to PostgreSQL 18? Moving them means re-baselining the notes.

## 2026-12-08 — feat/dto-projections (brief w4) — PR #51, MERGED as 92c5ccb

- Worker: agent.exit 0, REPORT.md present, slices 1–5 delivered (runtime port, AliasToBean generator, package targets, JIT+AOT scenarios with the Ordering `SummarizeOrder` step, ADR-0015). Not done: the Verification Plan benchmark.
- Merge of `origin/main` (5213274): one conflict in `src/Torpor.Generators/AnalyzerReleases.Unshipped.md`. Renumbered the projection diagnostics TORP0044–0054 to **TORP0045–0055** (release file, ProjectionDiagnostics.cs, generator and sample tests, ADR-0006, ADR-0015). Main's TORP0044 ("More than one Schema") was kept. Merge commit c9502bb.
- What I ran on the merged branch:
  - csharpier: clean (867 files).
  - Release build `--no-incremental`: 0 warnings, 0 errors.
  - `dotnet test`: 3396 total, 0 failed, 3092 succeeded, 304 skipped (AOT scenarios).
  - pack: ok.
  - AOT script: exit 0, 308 passed, 0 `IL####` warnings.
  - `scripts/test-package-consumers.sh`: ok (5 consumers).
  - CI: `build`, `npgsql-aot` and `aot-spikes` all green.
- Mutation re-run: removing the emitted `IsDBNull` guard in `ProjectionEmitter` made 4 generator tests fail (for example `ANullInANonNullableMemberThrowsNamingTheMemberAndTheColumn`). Reverted afterwards.
- Ordering walkthrough: no check dropped versus origin/main; one step added (`SummarizeOrder`).
- Reviews: backend, architecture and blind (round 1) all returned APROVADO COM RESSALVAS. The worker's own blind rounds: REPROVADO, REPROVADO, then APROVADO COM RESSALVAS.
- My commit f0a6181:
  - Phase 6 of `plans/query-apis-sql-and-ast.md` marked Complete, with its summary.
  - `plans/developer-journey-8020.md` intro line updated.
  - ADR-0006: public surface now lists ProjectionColumnMap and ProjectionMember; names table has `IResultTransformer` and `IProjection` rows.
  - CONTRIBUTING: a note on `InterceptorsNamespaces` for `ProjectReference` consumers.
  - Rewrapped a long comment line. The doc edits were made by a Sonnet subagent, then checked by me.
- Reservations (also in the PR body):
  - `ProjectionColumnMap[int]` returns -1 for an absent member, but `Absent` is internal.
  - `ProjectedTypeReader` collects diagnostics on the instance.
  - `MemberRole` is one flag plus three mutually exclusive strings.
  - Projections reuse `Mapping.Reading` helpers; a shared namespace would fit better.
  - `ProjectionShape.NullInMember` is a public exception factory.
  - An `init` property with an initializer still requires a column (differs from NHibernate).
  - TORP0054 is an error under `<Nullable>disable</Nullable>`.
  - The reader and its cache slot are created in `SetResultTransformer`.
  - The property and the target are both named `TorporEnsureGenerator`.
  - Worker-listed gaps: List() accepts a null from a hand-written Read; CS8601 in oblivious generic variants; TORP0053 location; a get-only override of a settable property is dropped; required fields are not matched to constructor parameters.
- Open questions for the owner:
  1. The DTO projection benchmark against Dapper, Dapper.AOT, EF Core and NHibernate (Phase 6 Verification Plan) was not run.
  2. `IProjection<TResult>` clashes with `NHibernate.Criterion.IProjection`, which is a different concept. `ResultTransformer<T>` replaces NHibernate's `IResultTransformer`. Both names come from ADR-0006. Keep them or rename before a release?
  3. `ISQLQuery<T>` has no `AsyncEnumerable()` yet.
- Follow-ups noticed:
  - `plans/query-apis-sql-and-ast.md` still shows Phase 5 as "Not started", although staged entity results appear to be on main (#39). Not checked further.
  - Commit 77c9cad's message (squashed now) names TORP0054 for what is TORP0055.

## 2026-12-08 — feat/tenancy-finishing (brief w6) — PR #52, MERGED as b20bd06

- Worker: agent.exit 0, REPORT.md present, all three items delivered (TorporOptions.TenantResolver factory; Delete of a pending Add accepted; AttachLoaders checks all collections before adopting any).
- Merge of origin/main (92c5ccb): no conflicts (merge commit 87f9bfc).
- What I ran on the merged branch:
  - csharpier: clean (871 files).
  - Release build `--no-incremental`: 0 warnings, 0 errors.
  - `dotnet test`: 3445 total, 0 failed, 3141 succeeded, 304 skipped (final tree).
  - pack: ok.
  - AOT script: exit 0, 0 `IL####` warnings.
  - CI: build, npgsql-aot and aot-spikes all green.
- Mutations re-run:
  - `TakesBackPendingAdd` forced false: the same 5 TenantAssociationTests fail as the worker reported.
  - `EnsureAdoptable` made a no-op: both `RefusedAddLeavesEarlierCollectionsOfTheEntityUnadopted` cases fail.
- Samples and the Ordering walkthrough are unchanged versus origin/main.
- Reviews (range 5449628..8ace1fe): backend, architecture and blind (round 1) all returned APROVADO COM RESSALVAS.
- My commit 2c4f43f (tests written by a Sonnet subagent, checked by me):
  - Two tests: a Delete returning to a DELETE of an unseen row stays refused; a Delete taking back an Add whose parent moved to another tenant stays refused. Removing `!IsUnseen` makes the first one fail.
  - The factory-null message now sits only on the factory path.
  - TenantResolver doc: a tenantless catalog never calls the factory, but a conflicting registration is still refused.
  - ADR-0013 Decision 9: the factory's resolver is not the container's `ITenantResolver`.
  - Plan Phase 6 summary line.
  - No second blind round: round 1 did not reject, and the follow-up was small.
- Reservations (in the PR body):
  - Only `TenantResolver` is read late. Other TorporOptions changed after AddTorpor show in IOptions but have no effect.
  - `CopyTo` keeps the TenantResolver with `??` but overwrites the other options.
  - OwnedTenantResolver holds two sources. The architecture reviewer suggests picking the source once (`ITenantResolverSource`).
  - Adoption refusal rules exist twice (EnsureNotShared and PersistentBag.Adopt*).
  - Generated `collection{i}` locals couple the ICollectionWriter calls by order.
  - Possible double blank line in the generated AttachLoaders.
  - The generator test does not pin the checks before the reference-loader assignment.
  - The `TenantRows.Deletes` fake counts all writes.
  - Static members are placed among instance members in OwnedTenantResolver.
- Open questions for the owner:
  1. `TenantAssignment`/`TenantOperations` naming and namespace (still open).
  2. Should TorporOptions stop being published through IOptions, except for the late-bound resolver (or should the resolver move to its own options type)?
  3. Should the factory path also expose its resolver as the scope's `ITenantResolver`, so application code and Torpor see the same tenant?

## 2026-12-08 — feat/xmin-concurrency (brief w9, pilot step 2) — PR #53, MERGED as 78e4a8d

- Worker: agent.exit 0, REPORT.md present. ADR and implementation both delivered.
  - The worker chose `RETURNING "xmin"` over the re-read that was proposed as the starting point.
  - I read the ADR and accept the choice. It costs 0 extra round trips. NHibernate's re-read in autocommit can accept a lost update.
- Merge of origin/main (b20bd06): one conflict, in `AnalyzerReleases.Unshipped.md`; both sides kept.
- Renumbered in the merge commit 7f7fdbb, only on lines this branch added:
  - ADR-0015 → **ADR-0016** (`docs/adr/0016-database-generated-version.md`);
  - TORP0045–0047 → **TORP0056–0058**, also added to ADR-0002's table;
  - benchmark note 0009 → **0010** (`docs/benchmarks/0010-generated-version-unmeasured.md`). I left 0009 free because the perf/phase-audit instructions assign 0009 to the audit note.
  - Pre-merge commit messages still say ADR-0015/TORP0045-0047.
- What I ran on the merged tree:
  - csharpier: clean (887 files).
  - Release build `--no-incremental`: 0/0.
  - `dotnet test`: 3692 total, 0 failed, 3364 succeeded, 328 skipped.
  - pack: ok.
  - AOT script: exit 0, 0 `IL####`.
  - CI: build, npgsql-aot and aot-spikes green.
- Mutations re-run:
  - `RETURNING` removed: 10 failures in Torpor.Tests.
  - Returned version not applied to the entity: 16 failures in Samples.Tests.
- Ordering walkthrough: only additions (`RenameCustomer`, `VerifyRenamedCustomer`); no check dropped.
- Reviews (origin/main..HEAD):
  - backend: REPROVADO on 3 missing blank lines; fixed in 969de22, re-review APROVADO.
  - architecture: APROVADO COM RESSALVAS.
  - blind round 1: APROVADO COM RESSALVAS. Its doc and test-name items were fixed in 969de22.
- My commit 969de22 (code part by a Sonnet subagent, checked by me):
  - the three blank lines;
  - a test renamed to what it pins;
  - a new test pinning the generator's `VersionGeneration` constants to the enum (a mutation fails it);
  - ADR-0016 renumbering leftover, ADR-0010 Open question 1, the per-session note in benchmark 0010, the Phase 4 plan line.
- Reservations (in the PR body):
  - The version kind is a bool in about 15 places (ADR-0016 Open question 5).
  - `BatchWriteChecks` is a mutable struct passed by value.
  - The returned-row read and `DisposeQuietly` are duplicated.
  - `ReturnedVersion` uses a bool plus a 0 sentinel.
  - `RequireReturnedVersions` fires after the commit and would not discard the session (unreachable today).
  - No test pins the failure order across writes of a batch.
  - `HasGeneratedVersion` is placed after methods.
  - No PG scenario combines xmin with Schema(...) tables or schema routing (correct by reading, per the architecture reviewer).
- Open questions for the owner:
  1. The `load-modify-flush --compare main` benchmark was not run. The reading executions are chosen per session, so one loaded `Customer` switches every later flush of that session. The run must include that case.
  2. `uint` in the core port `IEntityPersistence.AcceptGeneratedVersion`; ADR-0016 accepts a later break.
  3. TORP0057, a PostgreSQL system-column rule, sits in the dialect-free generator (ADR-0016 Open question 3).
- Follow-up: tell the FluxoEscolar peer that `xmin` concurrency (pilot step 2) is on main.

## feat/fetch-strategies (brief w7) — PR #54, merged as `aeac2fb` (2026-12-08)
- Worker exit 0, report PARTIAL: steps 1 (baseline, note now `docs/benchmarks/0011-loading-parents-and-children.md`) and 2 (ADR, now **ADR-0017**) done; step 3 shipped only batched lazy **collections** (`OneToMany(...).BatchSize(n)`, `fk = ANY($1)`, `InArrayPredicate`, `IParameterBinder.AddArray`, TORP0059). NOT built: reference batching (`ClassMapping<T>.BatchSize`), `ICriteria<T>.Fetch`, `Get` with a fetch, `CallStaging`, `QueryBatch`.
- **Decision: merged although below the brief's stated minimum** (minimum was steps 1+2+slice 2 incl. references). Reasons: the ADR's design is sound (my reading and the architecture reviewer's); the collection half is coherent, tested and fixes the measured N+1 (b, M=100,N=100: 20.83 ms/101 RT → 7.87 ms/5 RT; hand-written ANY 4.65 ms/2 RT); ADR status, consequences and the plan say plainly what is open; leaving it open would rot against main. Owner may disagree: the remaining slices need a follow-up worker task.
- Renumbering at merge: ADR-0016→0017, note 0010→0011, TORP0056→0059 (planned TORP0057→0060); ADR-0002 table gained TORP0059.
- Supervisor changes: `BatchSize` moved to `Torpor.Sessions.Associations` (namespace cycle, architecture review); tests for candidate exclusions (altered id, forgotten, foreign tenant via `IsOwned`, added owner in window, tenant bound after the key array); layout fixes; ADR status/consequences split shipped vs planned; spec §5.5 pointer; plan section "Fetch strategies" in `plans/developer-journey-8020.md`.
- Verification (mine, on c5a3eb4; 928e99f only added blank lines in one test file, sample tests 677/0 failed after it): csharpier clean (911 files); build 0/0; tests 3783 total, 0 failed, 343 skipped (AOT, run by the script); pack 7 packages; AOT script exit 0, 0 IL warnings, 349 tests 0 failed. CI on PR #54: build, aot-spikes, npgsql-aot green. Mutations I ran: drop candidates in `Gather` → 12 fail; drop `IsOwned` → tenant test fails (both TFMs). Walkthrough: no check dropped (83 → 91 strings).
- Reviews: backend REPROVADO ×2 (member order, blank lines; fixed) → APROVADO (round 4); architecture APROVADO COM RESSALVAS; blind round 1 APROVADO COM RESSALVAS.
- Reservations: `ExecutionProgress` flag in the materializer (move array-failure translation to `QueryRun` before fetch lands; the "enable arrays" message can mislead for an unsupported key type); `IsOwned`/`Gather` use `TenantMismatchException` as control flow; batch path requires FK provider type/equality = owner key's (citext/collation/type mismatch throws where the scalar path works) — document or fall back; array selects rendered for non-batching edges; `SelectByKeys`/`TryGetSlot`/`KeyCollector.Batch<T>` unused in production; scalar+batched strategies in one loader class, tracker binds itself to loaders after construction; skipped candidates behind the mark never revisited (documented); no PostgreSQL two-tenant / schema-route / versioned-children / no-arrays-source batch scenarios; batched path ~1.7× hand-written ANY, allocations several times higher.
- Open questions for the owner: ADR-0017 "Open questions" 1–11 (notably `Fetch` without `SelectMode`, `Get(id, association)` not an NHibernate name, `<Stem>Associations`, one-round-trip `DbBatch` for criteria fetch, Decision 4 making a tracked `LazyRef` readable after dispose — changes ADR-0008 for every reference); whether to queue the remaining slices as a worker task. Data sources must call `EnableArrays()` (Npgsql slim) for batched loads — user-built tenant routes too.
- Follow-ups noticed: `tests/Torpor.Tests/Sessions/Loading/BatchSizeTests.cs` still under `Loading/` after the namespace move. Process note: twice this run a subagent's completion notification arrived before (or with different content than) its real commit — verify subagent claims against `git log` before acting.

## perf/phase-audit (brief w3) — PR #55, merged as `f2702f3` (2026-12-08)
- **Worker:**
  - exit 0, REPORT.md present.
  - Measurement and benchmark code only; no change under src/, tests/ or samples/.
  - The worker also pushed `perf/tenancy-audit` (tenant-scan benchmark on the pre-merge `feat/multi-tenancy`). It is not merged and I left it in place.
- **Integration:**
  - Merged origin/main (`5ebd065`). One conflict, the seed TRUNCATE: took main's version, which truncates all three tables; same intent on both sides.
  - Completed the benchmark `NoLoaderSession` and `CollectionOwnerKey<…, TOwnership>` for ADR-0017's loader contract. Only the benchmark project broke; the tests did not.
  - Note renumbered 0008 → `docs/benchmarks/0009-developer-journey-audit.md`; no other file referenced the worker's 0008.
- **Fixes in `bd6ce98`** (Sonnet subagents, checked by me):
  - one shared `NoLoaderSession` and `SessionInternals` under `Torpor.Benchmarks.Sessions`, with a checked cast;
  - comments corrected;
  - an integration note in 0009 saying the numbers are of `96a6ec4` and were NOT re-measured on today's main, whose seed now gives orders 1–400 lines or customers;
  - "3.6 times as much";
  - the reproduce comment;
  - the tenant-scan numbers dated to the pre-merge branch;
  - the plan's "unmeasured" lines point to 0009, plus a new "Performance audit" section.
- **Verification** (mine, merged tree):
  - csharpier clean (917 files);
  - build 0 warnings / 0 errors;
  - tests 3783 total, 0 failed, 3440 succeeded, 343 skipped (AOT-only);
  - pack 7 packages;
  - AOT script, run by the pre-commit hook on the merge: 349 tests, 0 failed; both walkthroughs completed;
  - `run-benchmarks.sh --job dry` on the new and touched benchmarks plus the end-to-end Torpor rows: exit 0, all rows produced results; run before and after the fixes;
  - CI green (build, aot-spikes, npgsql-aot);
  - no tests or mutations apply (benchmark and docs only).
- **Reviews:** backend, architecture and blind (round 1) all APROVADO COM RESSALVAS.
- **Findings** (copied from note 0009; JIT, `f0588e9` vs `96a6ec4`, 3 rounds per side plus a control set):
  1. Confirmed regression, clean flush: 24.02 → 85.78 ns for one order (+257%); about 43 ns per tracked order on head.
     - The cascade pass is 29.9 ns for one order, then about 19 ns per further order.
     - The remaining ~33 ns is not isolated; by reading, it is the three-kind cursor walk (about 6 ns per entry per scan, measured).
     - Every auto-flush before a query pays this.
  2. Probable, not isolated: InsertMany at 100 (+10.9% / +13.8% P50, +494 B per order) and UpdateMany at 100 (+32.5% / +8.9%, +813 B per order).
  3. Lookahead: about 19 ns per clean versioned entity.
  4. About 0.9 KB more per get-by-id session.
  5. Bag: 14.4 ns and 64 B per order.
  6. Implicit transaction: +51 µs at 10 updates, none at 100.
  7. Tenant ownership scan: about 2.4 ns per entry (pre-merge code).
  - Round-trip-bound rows are within noise (about 15% resolution).
  - Top costs to fix, recommendations 1–5:
    1. a fast path in generated `CascadeCollections`;
    2. per-tracker new/removed counts so the cursor skips empty steps;
    3. reuse of the lookahead's ColumnSets (contract cost with converters);
    4. caching `CollectionSupport` in `CompiledEntity`;
    5. profiling InsertMany and UpdateMany at 100.
- **Reservations:**
  - `SessionInternals` uses an UnsafeAccessor by field name `_trackers`; a rename fails only at benchmark run time.
  - The lookahead benchmark copies `Session.HasCheckedWrite` by hand.
  - `OneToMany[0]` assumes `Lines` is the only collection.
  - Seed ranges are not validated.
  - `ImplicitTransactionBenchmarks` does not check affected rows.
  - The EF baseline reads 8 columns, Torpor reads 9 (documented in the note).
- **Open for the owner:**
  - whether to act on recommendations 1–5;
  - the Native AOT pass (not run);
  - the 0005/0006 gates on an entity without a collection and an unversioned entity;
  - re-measuring on today's main (tenancy, xmin and batched loading changed the flush path);
  - bringing the tenant-scan benchmark from `perf/tenancy-audit` to main.
- **Follow-up:** a worker task "profile and re-measure on main" would close findings 1–2.

## feat/provided-connection (brief w8, pilot item 2) — PR #56, merged as `a48588a` (2026-12-08)
- **Worker:**
  - exit 0, REPORT.md present.
  - ADR-0018 plus slices 1–5. Slice 6, the Ordering sample, was skipped and the ADR explains why (Amendment 7).
- **Integration:**
  - Merged origin/main (`f2702f3`) with no conflict.
  - No TORP ids, ADR numbers or benchmark-note numbers collided: ADR-0018 and note 0012 are free on main.
  - I read ADR-0018 myself and found its design sound. Every new public name is NHibernate's (`WithOptions`, `Connection`, `Tenant`, `OpenSession`) or justified in the ADR (`Transaction(DbTransaction)` is D1; the sealed `SessionBuilder` is D6).
  - The title is marked `!` for Amendment 5: an owned `BeginTransactionAsync` with an active transaction and a cancelled token now throws `InvalidOperationException` instead of `OperationCanceledException`.
- **Fixes in `6b7f1a4`** (Sonnet subagent, checked by me):
  - `ISession`, `SessionBuilder` and the spec said "a failure before anything was sent leaves the session usable". That is wrong for flushes; the text now follows ADR-0018 Decision 5.
  - The "does not belong" message blamed a completed transaction; it now names a closed connection.
  - XML docs rewrapped and a split cref fixed.
  - The plan section "Supplied connection (pilot item 2)" was added.
- **Verification** (mine, merged tree):
  - csharpier clean;
  - build 0 warnings / 0 errors;
  - tests 3871 total, 0 failed, 3516 succeeded, 355 skipped (AOT-only);
  - pack exit 0;
  - AOT script exit 0, 361 tests, 0 `IL####`; both walkthroughs completed, samples/ unchanged;
  - CI green (build, aot-spikes, npgsql-aot).
  - Mutations re-run:
    - `SuppliedTransaction.FailedInside` as a no-op: 15 of 52 Supplied* tests fail;
    - routing refusal removed: 2 fail.
- **Reviews:** backend, architecture and blind (round 1) all APROVADO COM RESSALVAS. The worker's own reviews were also all approved with reservations.
- **Reservations:**
  - `TenantSelection` allows `default` as None.
  - `SessionFactory.Open` uses `if` on the nullable pair, where a `ConnectionSelection` would fit (Amendment 8).
  - `IsConnectionOf` creates an unopened connection per supplied open, compares exact types, and refuses wrapped connections.
  - After the application ends its transaction, a read miss is not discarded and identity-map hits still answer. That nothing runs in autocommit relies on the driver refusing to enlist in a completed transaction.
  - Member order in `OwnedBySession` and `TenantSelection`.
  - The ADR body keeps the pre-rename names `RollbackOnlyOnFailure`/`MarkRollbackOnly`.
  - No fake test for a criteria, lazy-load or collection driver failure inside a supplied transaction.
- **Open for the owner:**
  - ADR-0018 open questions 1–7:
    1. a connection without a transaction;
    2. `IsDirty()`;
    3. `FlushMode` on the builder and hosting's `DefaultFlushMode`;
    4. wrapped connections;
    5. savepoints;
    6. Torpor setting or verifying `app.tenant_id`;
    7. a hosting integration (scoped connection and transaction).
  - The benchmark gate: note 0012 is a local fallback with a short job (allocations identical, times within noise); the cloud `--compare main` run is pending.
  - There is no Ordering sample step.
- **Follow-ups:**
  - Tell the pilot (FluxoEscolar) peer that supplied-connection sessions are on main.
  - The pilot must call `Flush` before its commit, and must roll back after any Torpor failure: PostgreSQL's COMMIT of an aborted transaction reports success and commits nothing.
