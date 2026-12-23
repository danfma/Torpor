# Developer journey (80/20): the features a first project needs

Make Torpor usable end to end in a real PostgreSQL worker, CLI or Native AOT service: deleting
entities, navigating associations, optimistic concurrency, typed queries with paging, multi-tenancy
and simple hosting. The breadth comes first and the depth later.
The rest of `plans/query-apis-sql-and-ast.md` (Phase 5 slice C streams, Phase 7) waits until this
plan is done; its Phase 6 (DTO projections) was delivered ahead of it on 2026-12-08.

Out of scope: schema generation or migrations (the owner chose to keep hand-written DDL), other
databases, the stateless session, JSON columns, second-level cache, N:N associations, eager
fetching beyond what a phase states, and fine performance work (recorded in `docs/benchmarks/`
instead).

## Decisions (confirmed with the owner on 2026-12-07)

| Topic | Decision |
|---|---|
| Mode | 80/20: breadth over depth. No customers, so breaking changes need no shims. Record each break in its commit and ADR. |
| Target | The owner's next project: PostgreSQL, a worker/CLI/Native AOT app. So Native AOT and start-up stay first-class, and hosting must not assume ASP.NET. |
| Typed queries | Generated criteria first: per-entity generated column metadata (`OrderColumns.Status`) and `session.Query<T>().Where(...).OrderBy(...).Skip/Take(...).List()`, rendered through the SQL AST. Compiled LINQ (interceptors) comes later, as the last phase, built on the same AST and criteria. |
| Schema | Skipped. DDL stays hand-written. |
| Multi-tenancy | Both models: a database or schema per tenant (one data source or `search_path` per tenant, resolved per scope) and a `tenant_id` column (an automatic filter on every Torpor-generated read and a fill on insert). |
| Typed accessors and mapped identifiers (spec §8 items 7–8) | Phase 5's generated column metadata is the shared base. The criteria API is decided here; typed per-entity accessors and identifier holes in native SQL stay open for the owner. |

## Conventions for every phase

Same as `plans/query-apis-sql-and-ast.md`, adjusted for 80/20:

- Work is delegated to agents with tight briefs. Every merge passes `backend-reviewer`,
  `architecture-reviewer` and a blind review (REPROVADO blocks), plus CI.
- Tests first; one mutation check on the phase's main rule.
- Benchmarks only when a phase changes a hot path (get by id, flush, hydration). They then use
  `scripts/run-benchmarks-cloud.sh --compare main --rounds 3 -- … --launchCount 3`. A performance
  concern goes into `docs/benchmarks/` and does not block the phase.
- NHibernate names and semantics first (memory: NHibernate familiarity); deviations go in the
  phase's ADR.
- Every phase updates the sample (`samples/Ordering`) so the feature is exercised end to end
  under Native AOT (`scripts/test-npgsql-aot.sh`).

## Phase 1: Delete and write ordering
Status: Complete (2026-12-07, PR #41)

- [x] ADR-0007 (short): delete semantics, NHibernate parity (`ISession.Delete(entity)`). It covers:
  - a removed state in the tracker;
  - `Get` of a removed entity returns null within the session;
  - `Add` of a removed instance re-adds it;
  - deleting a new, unflushed entity cancels its insert;
  - a delete affecting 0 rows: an error or silent, decided with the Phase 4 version check in mind.
- [x] `ISession.Delete`/`DeleteAsync` (the async form only if it is needed for symmetry; Delete does no I/O), a `DeleteStatement` AST node and dialect
  rendering, the generated key binding.
- [x] Flush ordering: inserts, then updates, then deletes, with a per-entity ordering hook for
  Phase 2's foreign keys. Keep batching and the implicit transaction intact.
- [x] Tests (fake database and PostgreSQL): delete of a loaded entity, of a new entity, and twice;
  `Get` after delete; delete inside and outside a transaction; failure rollback keeps the delete
  pending.
- [x] The sample deletes an order.

### Verification Plan
- Build 0/0; all tests pass; `scripts/test-npgsql-aot.sh` exit 0, 0 IL warnings.
- Mutation: removing the removed-state check in `Get` makes a test fail.
- Get-by-id and load-modify-flush: `--compare main`, no regression (the tracker states changed).

### Phase Summary
- ADR-0007 (Accepted). `ISession.Delete` marks for deletion with no I/O; tracker states Removed, Deleting and Gone; the DELETE and the identity-map removal use the tracked key. An altered identifier throws at flush and at `Delete`. `Delete` then `Add` of an instance the session never saw sends an INSERT.
- Public `DeleteStatement` AST node and `ISqlDialect.Write(DeleteStatement, …)` (a break for third-party dialects and for `ISession` implementers).
- `FlushOrder` owns the order: inserts, updates, then deletes in reverse, by a per-tracker `FlushRank` (0 until Phase 2). Each pending write carries its tracker.
- Deviations: deleting an untracked instance sends no prior select; an identifier change with no other change is not detected; under `FlushMode.Manual` a query can return a removed entity.
- Carried to Phase 2: a per-type rank cannot order a self-referencing FK or a cycle; a tracker created re-entrantly mid-flush may wait for the next flush; tombstone entries are never compacted.
- Verification: build 0/0; tests 1921 total, 0 failed; AOT script exit 0, 0 IL warnings; mutation checks on the removed-state check and the altered-instance check fail tests. Reviews: backend, architecture and blind, three rounds. Implemented by Sonnet agents under Claude supervision (lite-opencode was unstable).
- Benchmark (`--compare main`: get by id, identity-map hit, load-modify-flush): see `docs/benchmarks/` if it shows a regression.


## Phase 2: Many-to-one associations
Status: Complete (2026-12-07)

- [x] ADR-0008: the mapping DSL for `ManyToOne<T>(...)`/`Reference`, following spec §2.3's
  `LazyRef<T, TId>`:
  - a generated struct in the domain assembly, its foreign key readable without loading;
  - the loader is a BCL delegate set by the session;
  - the sync loading trade-off is spec risk 13;
  - it decides the null FK, the not-found behaviour, and what happens to a lazy reference used
    after the session is disposed.
- [x] Generator: `LazyRef<T, TId>` emission, the FK column read/write, and the diagnostics (a
  `readonly` lazy field, an unmapped target type).
- [x] Session: resolving through the identity map first, then a get-by-id; setting a reference
  marks the FK dirty.
- [x] Flush ordering: parent inserts before the children that reference them.
- [x] Tests: lazy load hits and misses the identity map; FK read without load; reassigning a
  reference updates the FK; a new parent and a new child flushed in the right order; disposed
  session.
- [x] The sample gains `Customer` and `Order.Customer`.

### Verification Plan
- Build 0/0; all tests pass; AOT suite exit 0, 0 IL warnings (the generated struct crosses
  assemblies, spec risk 1).
- Mutation: flushing the children before the parents makes the FK-ordering test fail.

### Phase Summary
- ADR-0008 (Accepted; NHibernate rows observed with `tests/Torpor.Reference.NHibernate`). `ManyToOne<TTarget, TId>("_field")` with `.Column(...)`; FK column `<member>_id`; nullability from the `TTarget` annotation; the FK converted by the target's id converter.
- New analyzer-only `Torpor.Domain` package generating `LazyRef<T, TId>` into `<RootNamespace>.LazyLoading` (FK readable without loading; `Set`/`SetId`/`Clear`); diagnostics TORP0028–0032.
- Runtime: one loader per session and reference (`AssociationLoaders`), sync `Value` through `Get` (identity map first), `ObjectNotFoundException`, `LazyInitializationException`; a lazy load during a flush or hydration hits the statement guard. A loaded reference whose instance's id differs from its key is refused before the write.
- Contracts reshaped for Phase 3: associations live in `EntityAssociations` (not `EntityShape`); `IEntityPersistence.Associations`/`AttachLoaders` are static abstract; flush ranks come from the reference graph (`FlushRanks`), parents inserted first and deleted last.
- Limits: self-references and cycles are rejected (TORP0031; workaround: a scalar FK field); no eager JOIN fetch; no transient-parent check (the database FK decides). The sample's `Order` gained `customer_id` (benchmarks on `Order` now read 9 columns).
- Verification: build 0/0; tests 2046 total, 0 failed; AOT script exit 0, 0 IL warnings, 160/160; mutation: zeroing the ranks or walking deletes forwards fails the insert- and delete-order tests. Reviews: backend, architecture and blind, three rounds.


## Phase 3: One-to-many collections
Status: Complete (2026-12-07)

- [x] ADR-0009: the mapping DSL for `OneToMany<T>(...)`/`Bag`, NHibernate parity.
  - the persistent collection (`PersistentList<T>`, spec §2.3), swapped in through
    `[UnsafeAccessor]`;
  - lazy initialization on first access;
  - `inverse` (the child's FK owns the relationship);
  - cascade (`save-update`, `delete`, `all-delete-orphan`);
  - orphan delete.
  - It decides which cascade styles ship first.
- [x] Generator and session: the collection's load query (by FK), dirty tracking of membership,
  cascade on flush and delete.
- [x] Tests:
  - lazy load;
  - add and remove with cascade;
  - an orphan deleted;
  - an inverse collection writes through the child's FK;
  - deleting a parent cascades;
  - a collection of a new parent.
- [x] The sample gains `Order.Lines`.

### Verification Plan
- Build 0/0; all tests pass; AOT suite exit 0, 0 IL warnings.
- Mutation: disabling orphan delete makes a test fail.

### Phase Summary
- ADR-0009 (Accepted; NHibernate bag behaviour observed in `tests/Torpor.Reference.NHibernate`). `OneToMany<TChild>("_field").Inverse("_childField").Cascade(Cascade.All | Cascade.DeleteOrphans)`; inverse bags only; the domain field is a plain `IList<T>` swapped for an internal `PersistentBag<T>`; no `Torpor.Domain` change.
- Lazy load by FK through the tracked query path (no auto-flush), `ISession.Initialize/InitializeAsync`, `LazyCollections.IsInitialized`; bags are bound to their session and adopted across sessions.
- Cascade runs at flush in a CPU-only pass (`CollectionCascadePass`), loading between rounds only for delete cascades; `Delete` stays I/O-free. Stricter than NHibernate: every member of a modified collection must point back to its owner, checked before any SQL. Orphans of a deleted parent are deleted too; untracked or moved members are skipped.
- Limits (ADR-0009): non-inverse/unidirectional collections, sets/lists/maps, many-to-many, eager fetch, `OrderBy`; an orphan re-added after a failed flush needs `session.Add`; `HasPendingWrites` ignores membership-only changes (latent); changing a collection does not bump the owner's version (Phase 4 decides).
- Deleting an `Order` (tracked or not) now selects its lines first. The bag per hydrated `Order` and the cascade scan were measured later in `docs/benchmarks/0009` (bag 14.4 ns and 64 B per order; cascade pass 29.9 ns for one order, about 19 ns per further order).
- Verification: build 0/0; tests 2210 total, 0 failed; AOT script exit 0, 0 IL warnings; mutations (orphan delete off, remove cascade off, back-reference check off) fail tests including PostgreSQL FK scenarios. Reviews: backend, architecture and four blind rounds; the last approved with reservations, addressed.


## Phase 4: Optimistic concurrency
Status: Complete (2026-12-07)

- [x] ADR-0010: `Version(...)` in the mapping DSL (an `int`/`long` counter first; a timestamp
  later if needed). The version is incremented and checked in the `UPDATE`/`DELETE` `WHERE`.
  0 rows affected throws `StaleObjectStateException` (NHibernate's name) and makes the flush
  fail as other write failures do. This closes Phase 7's "0-row UPDATE" carry-over of the query
  plan for versioned entities.
- [x] Generator, statements (AST) and the flush failure path; how a stale flush leaves the session
  (discard or rollback-only, per ADR-0004's rules).
- [x] Tests: two sessions update the same row (the second fails); delete of a stale entity; the
  version increments; unversioned entities unchanged.
- [x] The sample's `VersionedEntity` uses it.

### Verification Plan
- Build 0/0; all tests pass; AOT suite exit 0.
- Mutation: removing the version predicate makes the concurrent-update test fail.

### Phase Summary
- ADR-0010 (NHibernate observed in `tests/Torpor.Reference.NHibernate/Versions`). `Version<int|long>("_field")`; versioned UPDATE `SET ..., version = $next WHERE key AND version = $old`, DELETE `WHERE key AND version = $old`; the in-memory version advances only after the whole flush succeeds; the counter wraps (`unchecked`), consistent in memory and database. TORP0038/TORP0039.
- A 0-row versioned write throws `StaleObjectStateException` (single command via `ExecuteNonQuery`, batches via `DbBatchCommand.RecordsAffected`); a provider that reports -1 for a versioned write throws `InvalidOperationException` (providers must report affected rows). Unversioned entities stay silent and pay nothing extra.
- After a stale flush the outcome is known: writes return to pending, an explicit transaction becomes rollback-only, an implicit one rolls back; the session is not usable for more writes or queries — recovery is a new session (NHibernate parity).
- A multi-write flush with a versioned update or delete runs in the implicit transaction instead of an atomic batch (the decision table lives in `WriteExecutionFactory.For(FlushProfile)`); the lookahead runs only where an atomic batch is possible. Costs measured later in `docs/benchmarks/0009`: lookahead about 19 ns per clean versioned entity; the implicit transaction +51 µs at 10 updates, no cost found at 100.
- Deviation: a collection membership change does not bump the owner's version (NHibernate does). Amends ADR-0004 and ADR-0007.
- Verification: build 0/0; tests 2373 total, 0 failed; AOT script exit 0, 0 IL warnings; mutation: dropping the version predicate fails 72 tests incl. PostgreSQL two-session scenarios. Reviews: backend, architecture, two blind rounds; reservations addressed.
- Pilot step 2 (2026-12-08, `feat/xmin-concurrency`, [ADR-0016](../docs/adr/0016-database-generated-version.md), amends ADR-0010/0004/0006): a database-generated version, `Version<uint>("_rowVersion").Column("xmin").Generated(VersionGeneration.Always)` (NHibernate's `generated="always"`). INSERT omits `xmin`; UPDATE/DELETE check `"xmin" = $n` bound as `int4` (`xid = int4`); INSERT/UPDATE end with `RETURNING "xmin"`, read in the write pipeline (0 extra round trips; chosen over NHibernate's re-read, which races in autocommit), and the value reaches the entity only after the flush is accepted. TORP0056-0058; the sample's `Customer` maps `xmin`. Counter path: same SQL and `ExecuteNonQuery`. Verified on the merged tree: 3692 tests, 0 failed, 3364 passed, 328 skipped (AOT-only); build 0/0; AOT script exit 0, 0 `IL####`; mutations (no `RETURNING`: 10 failures; returned version not applied: 16). Open: the `--compare main` benchmark (`docs/benchmarks/0010`, the reading executions are chosen per session); no scenario combines `xmin` with schema-qualified tables or schema routing (correct by reading).


## Phase 5: Typed queries (generated criteria)
Status: Complete (2026-12-07)

- [x] ADR-0011: the criteria API.
  - Generated per-entity column metadata in the mapping assembly (`OrderColumns.Status`, typed by
    the member's domain type, value objects included).
  - The API: `session.Query<T>()` with `Where` (`Eq`, `Ne`, `Lt`/`Le`/`Gt`/`Ge`, `In`, `IsNull`,
    `Like`, `And`/`Or`/`Not`), `OrderBy`/`Desc`, `Skip`/`Take`, and `List`/`UniqueResult`/`Count`
    (sync and async).
  - Tracked results through Phase 5 slice B's path (staging included).
  - Rendering through new AST nodes (`!` for third-party dialects, ADR-0006 Decision 1):
    parameterized `LIMIT`/`OFFSET` and `ORDER BY`.
  - Names familiar to NHibernate users (`QueryOver`/Criteria vocabulary where it fits).
  - Lambdas and LINQ are out of scope for this phase.
- [x] Generator: the metadata types and their diagnostics; the AST nodes and PostgreSQL rendering;
  the query execution reuses `QueryRun`/`QueryCommand`/`FlushPolicy`.
- [ ] (Not done: needs the owner) Optional, only if the owner approves spec §8 item 7 by then: typed per-entity accessors on the same
  metadata.
- [x] Tests: each operator; value-object parameters; paging; ordering; auto-flush before a query;
  results tracked and deduplicated; the SQL rendered for each node.
- [x] The sample lists orders by status, paged.

### Verification Plan
- Build 0/0; all tests pass; AOT suite exit 0, 0 IL warnings.
- Mutation: dropping a `Where` term makes a test fail.
- A same-run benchmark (cloud, JIT and AOT) of a paged criteria query against Dapper, EF Core and
  NHibernate.

### Phase Summary
- ADR-0011 (revised after an architecture review of the draft). Generated `<Entity>Columns` descriptors in the mapping assembly hold the persistence's cached `EntityShape` and the physical ordinal (no second registration); `Column<TEntity,TValue>` with non-nullable operator values, `TextColumn` (the only one with `Like`), `Order` values from `column.Asc()/Desc()`.
- `session.Query<T>()` returns an immutable, reusable `ICriteria<T>` (`Torpor.Sessions.Queries.Criteria`): `Where` (Eq/Ne/Lt/Le/Gt/Ge/In/IsNull/IsNotNull/Like, `Restrictions.And/Or/Not`), `OrderBy`, `Skip`/`Take`, `List`/`UniqueResult`/`Count` sync and async. `Count` returns long and ignores order and paging (deviation from NHibernate's `RowCount`); paging without `OrderBy` is documented as nondeterministic.
- A session-free `CriteriaDefinition` renders through a command-shape strategy (select/count) cached per `CriteriaRenderContext` (the Phase 6 tenant filter's seam); execution reuses `QueryRun`/`EntityQueryRun`/`FlushPolicy`; rows materialize through `OrderedColumns`, bypassing the text-keyed column-map cache; ordered and native materializers share one implementation.
- SQL AST: per-operator nodes, `SelectStatement` owns ORDER BY and parameterized LIMIT/OFFSET, `CountStatement`; 15 new required `ISqlDialect` overloads (a break for third-party dialects). TORP0040.
- Sample: an `IDraftOrders` domain port implemented in persistence lists drafts paged on the hosted walkthrough.
- Gaps (recorded in the PR): not every test was seen red before implementation (several started as compile errors); parts of the ADR's exhaustive test matrix are not covered; no benchmark run.
- Verification: build 0/0; tests 2527 total, 0 failed; AOT script exit 0, 0 IL warnings; mutation: dropping a repeated `Where` term fails the test. Implemented with opencode (GPT-6.1 Sol) under Claude supervision; reviews: backend (rejected once on style, fixed), architecture (ADR and code), two blind rounds.


## Phase 6: Multi-tenancy
Status: Complete (2026-12-08; column model and routing)

- [x] ADR-0013: two models, both opt-in.
  - **Database or schema per tenant:** a tenant resolver that picks the data source (or sets
    `search_path`) when a session opens; one compiled catalog shared by every tenant.
  - **`tenant_id` column:**
    - mapped with `TenantId(...)`;
    - the session's tenant fills it on insert;
    - every Torpor-generated read filters on it: get by id, criteria queries, lazy loads,
      collections;
    - an update or delete across tenants is refused.
    - Native SQL is not filtered; the user's SQL is their own. It is documented, with an
      optional way to bind the tenant as a parameter.
    - It decides the session API for setting the tenant, and what happens without one.
- [x] Session, statements and criteria changes; the generated column metadata exposes the tenant
  column.
- [x] Tests: isolation for each read path; insert fills; cross-tenant update refused; database per
  tenant uses the right data source; no tenant set behaves as decided.

### Verification Plan
- Build 0/0; all tests pass; AOT suite exit 0.
- Mutation: removing the filter from one read path makes an isolation test fail.

### Phase Summary
Column model (ADR-0013, accepted for this part), merged 2026-12-08:
- `TenantId(...)` mapping (Guid-backed value; TORP0041–0043); a factory with a tenant-scoped entity requires `OpenSession(tenant)`; `OpenSession(TenantScope.Global)` is the explicit, fail-closed session for global work; `SessionFactory.RequiresTenant`; `TenantIsolation` option.
- Isolation on every Torpor-generated path: get by id, criteria (list, unique, count) through the render context, lazy many-to-one, collection and cascade loads, orphans, native entity rows; rows are checked before they reach the identity map or staging; UPDATE and DELETE bind the session tenant and require one affected row (`StaleObjectStateException`), with or without a version.
- Admission: `Add` fills the tenant only when it admits (a refused Add leaves the entity untouched); identity conflicts are reported before ownership; a detached `Delete` accepts an unset tenant; global→tenant associations are rejected, tenant→global lookups allowed.
- Hosting: a scoped `ITenantResolver` (core port) resolved once per scope; the resolver Torpor uses is the one it validated, and one registered after `AddTorpor` fails closed; the root guard always applies with tenancy.
- Native SQL scalars/DTOs and `ExecuteUpdate` are not filtered (documented).
- Finishing round (2026-12-08, `feat/tenancy-finishing`): resolver factory `TorporOptions.TenantResolver` (ADR-0013 Open question 8; read late through `IOptions<TorporOptions>`, so a test host's `Configure`/`PostConfigure` after AddTorpor replaces it; refused together with a registered `ITenantResolver`); a Delete that only takes back a pending Add is accepted with no SQL, while a Delete that would write stays verified (ADR-0013 Decision 6); the generated `AttachLoaders` checks every collection before adopting any (ADR-0009). Verified on the merged tree: 3441 tests, 0 failed, 304 skipped; 0 build warnings; AOT script 0 `IL####`. Open for the owner: `TenantAssignment`/`TenantOperations` naming and namespace; only `TenantResolver` is read late, other `TorporOptions` changed after AddTorpor show in `IOptions` but have no effect; the factory's resolver is not the container's `ITenantResolver`. Ownership scans: about 2.4 ns per tenant-owned entry (`docs/benchmarks/0009`, measured on the pre-merge `feat/multi-tenancy`, not re-run on `main`).
- Verification: csharpier 0; build 0/0; tests 2940 total, 0 failed; pack 0; AOT script exit 0 (217/217, 0 IL warnings); two-tenant PostgreSQL scenarios under JIT and Native AOT; mutation checks per rule. Seven blind-review rounds in total; the last two approved with reservations. Implemented with opencode (GPT-6.1 Sol) and Claude Fable agents (the last round on a cloud sandbox) under Claude supervision.

Routing (database or schema per tenant), merged 2026-12-08:
- `TenantIsolation.Database(routes)` with `IMultiTenancyConnectionProvider.ResolveProvider(tenant)` (NHibernate's name) and the immutable `TenantRoutes` registry; one catalog compiled against the template provider and shared by every route; the route is resolved once at `OpenSession(tenant)`; unknown, null or incompatible routes (another dialect or binder) fail before any connection exists; a global session uses the template.
- Npgsql schema per tenant: `NpgsqlTenantSchema.CreateDataSource(connectionString, schema)` sets `pg_catalog, "<schema>", pg_temp` (validated and quoted `PostgreSqlSchemaName`, no `public`/`$user` fallback), refuses `No Reset On Close=true`, and verifies existence and USAGE once per route.
- Hosting: `TorporOptions.TenantIsolation` or `TenantConnectionProvider` (built from the root services, which refuse scoped tenancy).
- Proof: two databases and two schemas with equal ids under JIT and Native AOT; pooled connection state reset after autocommit, commit, rollback, cancellation and dispose; the hosted sample routes one database tenant and two schema tenants (its role needs CREATEDB and CREATE).
- Not proven (ADR-0013): reset failures other than a terminated backend; an unknown write outcome on a route; concurrent first opens; PgBouncer and multi-host data sources. Unmeasured costs: `docs/benchmarks/0008`.
- Open for the owner: two hosting options for one concept; `SessionFactory.Provider` is the template under routing.
- Verification: csharpier 0; build 0/0; tests 3133 total, 0 failed; pack 0; AOT script exit 0 (263/263, 0 IL warnings). Mutation: sessions routed to the template fail 18 of 24 routing scenarios and all 22 schema scenarios. Implemented by a Claude Fable agent on a cloud sandbox, with backend, architecture and three blind review rounds there.


## Phase 7: Hosting
Status: Complete (2026-12-07)

- [x] `Torpor.Hosting` package (or an extension in an existing package, decided in a short ADR):
  `services.AddTorpor(...)` registers the `SessionFactory` (singleton) and an `ISession` per
  scope, plus the tenant resolver from Phase 6. It works under the generic host (worker/CLI), not only
  ASP.NET Core, and is Native AOT-safe (no reflection-based registration).
- [x] Tests and a worker sample (or the existing sample on the generic host).

### Verification Plan
- Build 0/0; all tests pass; AOT publish of the hosted sample with 0 IL warnings.

### Phase Summary
- ADR-0012 (Accepted; the hosting ADR took 0012, so multi-tenancy is ADR-0013 and compiled LINQ ADR-0014). New `Torpor.Hosting` package, dependent only on the DI and Hosting abstractions.
- `services.AddTorpor(provider | Func<IServiceProvider, DatabaseProvider>, register, options)`: `SessionFactory` singleton, `ISession` scoped and disposed with its scope (an open transaction rolls back; disposing never commits); no reflection, AOT-safe; a second call throws.
- Mapping validation at host start through `IHostedLifecycleService.StartingAsync` (before other hosted services; opt-out option); a guard refuses resolving `ISession` from the root provider (guaranteed for Microsoft.Extensions.DependencyInjection); `DefaultFlushMode` option.
- Deviation from the plan: the tenant resolver is deferred to Phase 6, which defines the tenant port in the core (it must work without DI); Hosting will resolve it per scope.
- The Ordering sample runs on the generic host: one `BackgroundService` runs each walkthrough step (constructor-injected `ISession`) in its own async scope; every cross-session database check of the earlier walkthrough was kept.
- Verification: build 0/0; tests 2408 total, 0 failed; pack 0 (incl. `Torpor.Hosting`); AOT script exit 0, 0 IL warnings. Mutations: `ISession` as singleton, startup validator off, async dispose via sync path — each fails tests. Implemented with opencode (GPT-5.6 Sol) under Claude supervision; reviews: backend, architecture, two blind rounds.


## Phase 8: Compiled LINQ
Status: Deferred (2026-12-07, owner decision)

- [ ] ADR-0014: `session.Query<T>().Where(o => o.Status == x)...` rewritten at compile time by an
  interceptor into Phase 5's criteria (no expression trees at run time).
  - the supported subset;
  - the diagnostics for what it can't translate;
  - how private fields and value objects are named;
  - the ADR-0006 interceptor rules (`InterceptorsNamespaces`, a `file`-scoped generated code).
- [ ] Generator interceptor, diagnostics and tests; the sample uses it.

### Verification Plan
- Build 0/0; all tests pass; AOT suite exit 0, 0 IL warnings.
- Every supported operator renders the same SQL as the equivalent criteria query.

### Phase Summary
- ADR-0014 written and reviewed, then deferred by the owner: the stable C# interceptor API replaces only the call target, so a `Where(o => o.Status == status)` lambda reaches generated code as a delegate and its captured values cannot be read without expression trees, closure reflection or compiler-internal names (all ruled out for Native AOT and stability).
- Alternatives not chosen: explicit state (`Where(status, static (o, s) => o.Status == s)`), EF Core-style `[UnsafeAccessor]` into compiler closures, an explicit code fix. The criteria API of Phase 5 stays the supported surface; revisit when C# offers argument/body interception.

## Performance audit

- Performance audit (2026-12-08, `perf/phase-audit`, `docs/benchmarks/0009`): JIT A/B of `f0588e9` against `96a6ec4`, 3 rounds per side plus a control set. One confirmed regression: the clean flush, 24.02 → 85.78 ns for one order (the cascade pass about half; the three-kind cursor walk the rest, by reading). Probable, not isolated: InsertMany and UpdateMany at 100 writes. Round-trip-bound rows within noise. Open for the owner: recommendations 1–5 of the note (cascade fast path, per-tracker counts for the cursor, reuse of the lookahead's column sets, caching `CollectionSupport`, profiling the 100-write flushes); Native AOT pass; the 0005/0006 gates on an entity without a collection and an unversioned entity; re-measuring on today's `main`.
- Clean flush (2026-12-08, `perf/flush-fast-path`, `docs/benchmarks/0013`): re-measured on today's `main` (146.9 ns for one order, 65 ns per further one); recommendations 1 (cascade fast path for an untouched bag) and 2 (per-tracker new/removed counts) applied: 70.9 ns for one order, about 22 ns per further one, 51–60% off sessions without collections; write benchmarks unchanged within ±10% noise. Remaining: the dirty check (~15 ns/order), recommendation 4 not done (support is per route and ownership), Native AOT not run.
- Many-write flushes (2026-12-08, `perf/write-path-allocations`, `docs/benchmarks/0014`): finding 2 of note 0009 re-measured by allocated bytes, which are exact; an allocation probe over a scripted driver (no database) attributes each phase of a 100-entity flush, and what Torpor controls is already near its floor (a new order costs about 570 B in the entry table and the cascade pass, a modified one nothing of its own beyond what the driver allocates). Two avoidable allocations removed (a zero-length snapshot per new owner, 24 B; a list of the checked writes of a batch, 120 B per versioned update) and pinned by tests; the 0010 gate added for an unversioned entity (`UnversionedUpdateMany`, `UnversionedLoadModifyFlush`). The +494 B/+813 B of note 0009 against `f0588e9` is not attributed (the old base was not rebuilt); the largest part of a write's allocation in the benchmarks is Npgsql's own parameters.

## Fetch strategies (owner request, 2026-12-08)
Status: Partially delivered (2026-12-08): measured, decided (ADR-0017), batched lazy collections shipped; query-level fetch of collections shipped (`feat/query-fetch`, ADR-0017 Amendment 2); reference batching and reference fetch open.

### Phase Summary
- Baseline `docs/benchmarks/0011-loading-parents-and-children.md` (same sandbox, round trips and statements counted): listing M parents and touching their children cost 1 + M round trips; hand-written `fk = ANY($1)` and JOIN/`DbBatch` contenders measured.
- ADR-0017 (Accepted, partially implemented): batch fetching with NHibernate's `BatchSize(n)` on collections and on the target class, query-level `ICriteria<T>.Fetch(...)` and `Get(id, association)` as a second statement keyed by the returned ids (never a JOIN, never a `DbBatch` re-evaluating the parents' predicate, so paging stays exact); mapping-level `Lazy(NoLazy)`/`Fetch(Join|Subselect)`, many-to-one JOIN fetch and nested fetch stay out.
- Shipped: `OneToMany(...).BatchSize(n)` (TORP0059 for a non-constant or < 1 size), public AST node `InArrayPredicate` with `ISqlDialect.Write` (`x = ANY($n)`), `IParameterBinder.AddArray<T>`, `BatchSize` value object in `Torpor.Sessions.Associations`; a touched bag loads with up to n - 1 pending bags of the same edge in tracking order from a per-edge mark (advanced only on success), rows stitched by the row's FK; candidates exclude forgotten, added, altered-identifier, foreign-tenant and shared/replaced-field owners. Npgsql slim data sources must call `EnableArrays()` (tenant schema data sources and the sample do).
- Measured after: M = 100, N = 100: 20.83 ms / 101 round trips -> 7.87 ms / 5 (hand-written `ANY` 4.65 ms / 2); M = 100, N = 10: 8.61 -> 1.65 ms. `Get` without fetch unchanged (117 us / 5.09 KB vs 117 us / 5.0 KB). Allocations remain several times the hand-written code's.
- Read-path allocations (2026-12-08, `perf/read-path-allocations`, `docs/benchmarks/0015`): the fetch's extra bytes over batched lazy loading were its staging set (a list and dictionary doubling to 10,000 children), not atomicity; staging in chunks with an index table, a one-step reservation when the staged set is published, no second list per owner and bag adoption of the read list cut bytes per child at 100 owners from 650 to 406 (lazy), 916 to 381 (fetch), 806 to 411 (`Get` with fetch); 100 x 100 allocates 3,986 / 3,742 KB against 6,323 / 8,858 KB; still 2.6 to 2.8 times the hand-written `ANY` form (the avoidable remainder, with bytes, is listed in the note). Pinned by `Torpor.Allocations.Tests` (bytes per child, and a fetch within 16 B per child of lazy loading); time was not shown to improve.
- Shipped on `feat/query-fetch` (ADR-0017 Amendment 2): generated `<Stem>Associations` with `OneToManyAssociation<TEntity, TChild>` per collection (TORP0012 extended); `ICriteria<T>.Fetch(association)` = the parents' statement unchanged, then one `fk = ANY($1)` (scalar for one owner) for the collections of all returned parents, filled before `List`/`UniqueResult` returns; paging and ordering on the parents only, `Count` ignores it, one auto-flush before the parents in the same implicit transaction, `CallStaging` publishes parents and children all or none; `ISession.Get/GetAsync(id, association)`: a hit initializes as `Initialize`, a miss is **two** round trips in one call (deviation: no `DbBatch`). PostgreSQL scenarios JIT + AOT, one Ordering walkthrough step. Measured (note 0011, last section): (b) M=100 drops 5 -> 2 round trips; N=10 1.51 -> 1.42 ms, N=100 9.14 -> 9.55 ms (slower) and more allocation (748 KB -> 941 KB, 6.3 -> 8.9 MB); (a) unchanged at 2 round trips.
- Open (designed in ADR-0017, not built): `ClassMapping<T>.BatchSize` and reference batching (case (c) still 1 + K), `ManyToOneAssociation` and reference fetch (need `ReferenceKeyReader` and Decision 4's loader), the one-`DbBatch` `Get` miss (`QueryBatch`), TORP0060 (unused), PostgreSQL two-tenant and schema-route fetch scenarios, the extra allocation of a 100-owner fetch. Owner questions: ADR-0017 "Open questions" 1-11 (notably `Fetch` without `SelectMode`, `Get(id, association)`, a reference readable after dispose under Decision 4).
- Verification: see the integration PR (build 0/0, full suite 0 failed, AOT script exit 0 / 0 IL warnings); mutations (drop candidates, altered-id, forgotten, `IsOwned`, added owner, mark advanced early, slot 0) each fail tests. Reviews: backend (rejected once for layout, fixed), architecture and blind approved with reservations.

## Supplied connection (pilot item 2, 2026-12-08)
Status: Delivered (2026-12-08, `feat/provided-connection`, [ADR-0018](../docs/adr/0018-supplied-connection.md), amends ADR-0006 Decisions 9-11 and ADR-0013 Decisions 1-2).

### Phase Summary
- `SessionFactory.WithOptions()` returns a `SessionBuilder` (NHibernate's `ISessionFactory.WithOptions()`): `Connection(DbConnection)`, `Transaction(DbTransaction)` (deviation D1, NHibernate takes no transaction), `Tenant(TenantIdentifier | TenantScope)`, `OpenSession()`. Validated at open: both or neither, routing (`TenantIsolation.Database`) refused before the route is resolved, the tenant policy as for `OpenSession`, the provider's connection type, an open connection, a transaction of that connection.
- Contract: Torpor never commits, rolls back, opens, closes or disposes what it did not create; `BeginTransaction` is refused; every flush and statement is enlisted in the supplied transaction (no autocommit, no implicit transaction); `FlushMode.Auto` flushes before Torpor statements, the last flush is the application's call, dispose never writes; any failure in a flush's write phase or a failed driver call of a read discards the session and the application must roll back (PostgreSQL's `COMMIT` of an aborted transaction reports success and commits nothing).
- Design: `SessionConnection` is abstract in `Torpor.Sessions.Connections` (`OwnedConnection`, `SuppliedConnection`; the per-statement members stay non-virtual), the ownership is chosen once (`SessionOwnership`: `OwnedBySession`, `SuppliedByApplication`), the user's transaction is an `IUserTransaction` slot (`SessionTransaction`, `SuppliedTransaction`). Owned path: allocations identical in `docs/benchmarks/0012-supplied-connection.md` (local fallback, short job; the cloud `--compare main` run is open).
- Verified on the merged tree: build 0/0; tests 3871 total, 0 failed, 3516 passed, 355 skipped (AOT-only); AOT script exit 0, 361 tests, 0 `IL####`; PostgreSQL scenarios under JIT and Native AOT (pilot shape with `set_config` and FORCE ROW LEVEL SECURITY, a raw outbox insert, commit, rollback, a discarded session whose commit commits nothing, Torpor disposes first, the application ends first). Mutations re-run at integration: `SuppliedTransaction.FailedInside` a no-op fails 15 tests; the routing refusal removed fails 2.
- [x] ADR-0025: `ISession.IsDirty()` without I/O or tracking mutation and always-readable `SessionState`; fake-database purity/lifecycle tests, public API contract, and supplied-transaction commit guard under PostgreSQL JIT/AOT.
- Open for the owner: ADR-0018 open questions 1 and 3-7 (a connection without a transaction, `FlushMode` on the builder, wrapped connections, savepoints, Torpor setting `app.tenant_id`, a hosting integration); no Ordering sample step (Amendment 7).

## First-user gaps (owner request, 2026-12-08)
Status: ADR-0019 built (2026-12-08, branch `feat/unidirectional-one-to-many`, slices 1 to 4; not merged); ADR-0020 built (2026-12-08, branch `feat/pessimistic-locking`, slices 1, 2a, 2b, 3 and 4; not merged); ADR-0021 designed, Proposed, awaiting the owner on its open questions, with implementable recommended defaults.

- [x] [ADR-0019](../docs/adr/0019-unidirectional-one-to-many.md) (built; no `samples/Ordering` step, Native AOT proven by the PostgreSQL scenarios; owner answered Open question 1: no scalar key in the child, an explicit-state reference type is a future ADR): unidirectional one-to-many, `OneToMany<T>(field).Key("parent_id")`; the child's INSERT carries the key (owner-confirmed), removal is an orphan DELETE, moves refused; every UPDATE/DELETE checks its affected rows.
- [x] [ADR-0020](../docs/adr/0020-pessimistic-locking.md) (built with the recommended defaults of its open questions; Native AOT proven by the PostgreSQL scenarios; deviations in its Amendment 3): pessimistic locking, `LockMode.Upgrade/UpgradeNoWait/UpgradeNoKey` (`FOR UPDATE`, `FOR UPDATE NOWAIT`, `FOR NO KEY UPDATE`) on `Get`, `Lock` and `ICriteria.SetLockMode`; a locked `Get` of a tracked entity verifies its row and version under the mode's lock; refused without a user transaction.
- [ ] [ADR-0024](../docs/adr/0024-owner-version-on-collection-change.md) (Proposed, 2026-12-09, revised three times after review; goal approved by the owner, design by the supervisor submitted with it; owner decided NHibernate parity with the owner's write first; `LockMode.Force` left as an open question): a membership change of a collection (key-owning or inverse) of a loaded versioned owner adds an owner guard, a version-only `UPDATE` (`SET "version" = $n`, or `SET "id" = "id" … RETURNING "xmin"`), in a new leading phase sent alone and verified before the rest of the flush, whose order (inserts, updates, deletes) is unchanged; the owner's own column changes follow in the update phase without a second version check (two statements, one increment, for the first user's `Touch`); `WriteKind.VersionOnly`, a "version due" flag in `EntityEntryTable`, `VersionWrite` on `BindUpdate`; removes the first user's `40P01` without the `23505` a shared batch would give; `.OptimisticLock(false)` opts a collection out.
- [ ] [ADR-0021](../docs/adr/0021-enum-mappings.md): enum storage `AsInteger()` (default), `AsString()` (exact member name) and `AsNativeEnum("type")`, generated `switch` converters, `[Flags]` integer only, unknown values throw.

## Session context (owner request, 2026-12-08)
Status: Designed (2026-12-08, `docs/session-context-adr`, [ADR-0023](../docs/adr/0023-session-context-and-repositories.md)); accepted in direction by the owner after the spike (`spike/session-context`, draft pull request #62, not merged). Closes specification §8 items 7 and 8. Each slice is written test-first from the ADR; the prototype is thrown away.

- [x] Slice 1: the context (`[Aggregate(typeof(T))]` on a partial class, a facade over `ISession`), one typed nested repository per root (`Get`, `Add`, `Delete`, `Query()`), and signature queries (a parameter named after a mapped member is an equality filter); TORP0072 to TORP0082. Implemented (ADR-0023, Amendment 1): a repository part in another file is picked up by the attribute's transform, as designed.
- [ ] Slice 2: `[Sql]` with mapped-name placeholders (`{Order}`, `{Order o}`, `{o.Status}`, `{Order.Status}`, `{o.*}`), quoted by the dialect and schema-qualified through a mapped-name hole of `CreateSQLQuery`; `:name` parameters; entity, scalar and DTO results; TORP0083 to TORP0088.
  - [ ] First, from slice 1's reviews ([ADR-0023](../docs/adr/0023-session-context-and-repositories.md), Amendment 1, "Known follow-ups"): one diagnostic carrier for the three pipelines (follow-up 1), one strategy per query kind covering eligibility, binding and emission (follow-up 2), and `EntityMap` exposing the criteria columns (follow-up 8). The other follow-ups of that list are done when their code is touched.
  - [ ] Then the reservations of slice 1's last review round (the same amendment, items 14 to 20): a shape rule for the user's repository part (a primary constructor is the likely case), names that collide with what the generator writes, nested and inherited member names, and the rules decided in two places.
- [x] Slice 3: `[Query]`, a C# query expression parsed by Roslyn and translated to criteria at build time, over what criteria run today (`where`, `orderby`, `Contains` as `In`), with exact error locations in every literal form; TORP0089 to TORP0092.
- [ ] Slice 4: the function-call node of the SQL syntax tree (a required `ISqlDialect` overload, `feat(sql)!`) and the layered functions of `[Query]`: a closed list of C# members, SQL-style names and `[SqlFunction]` declarations; TORP0093 to TORP0095.
- [ ] Reserved, each when its dependency exists: paging (approved by the owner on 2026-12-22, not built; its own branch) and DI registration (owner's answer), `LockMode` and `Initialize` forwarders (ADR-0020, ADR-0022), provider overrides `[Sql<TDialect>]` (a second dialect), `jsonb` member paths (`jsonb` mapping), projections, joins and aggregates in `[Query]` (the same in criteria).

Open for the owner: ADR-0023 open questions 1 to 12, except 3 and 6, accepted as recommended on 2026-12-22 (the attribute's name, repository naming, paging, DI, synchronous twins, literals, parameter types, statements without a result, the repository of a key-owning child, the two parameter spellings, the marker class, a tenant parameter in `[Sql]`), each with a recommendation and a default the slices can build on.

## Final Recap
_(write when all phases complete)_

## Deployment Plan
_(write when all phases complete; no NuGet release until the owner asks)_
