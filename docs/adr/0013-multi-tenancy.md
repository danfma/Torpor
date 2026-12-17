# ADR-0013: Multi-tenancy at the session boundary

- **Status:** **Accepted and implemented**: the column model (2026-12-07) and database/schema routing (2026-12-08, slice C2b).
- **Date:** 2026-12-07
- **Amended by** [ADR-0022](0022-explicit-reference-state.md) (2026-12-10): wherever this ADR says a lazy reference loads (`LazyRef`, the test `LazyReferenceCannotLoadAnotherTenant`), the load is now `Initialize(Async)` or a query's fetch, which carry the same tenant predicate and report a key of another tenant as `ObjectNotFoundException` ("not visible to this session"); reading a reference never loads.
- **Amended by [ADR-0018](0018-supplied-connection.md) (2026-12-08):** Decisions 1 and 2: `SessionFactory.WithOptions()` opens column or untenanted sessions over a supplied connection; a factory with `TenantIsolation.Database` refuses a supplied connection.
- **Amended by** [ADR-0033](0033-stateless-session.md), Decision 6 (slice 5): hosting also registers `IStatelessSession` scoped, and the tenant of a scope is resolved once into an internal scoped holder that both session types read (Decision 9 below).
- **Scope:** Phase 6 column isolation, scoped hosting, and a database or a schema per tenant through per-route pools. Shared-pool schema switching is not part of it.
- **Builds on:** [ADR-0004](0004-dialect-binding-and-runtime-contract.md) (compiled catalog, typed binding and write outcomes), [ADR-0006](0006-query-runtime-contract.md) (SQL AST, native SQL and staging), [ADR-0007](0007-session-delete.md), [ADR-0008](0008-many-to-one.md), [ADR-0009](0009-one-to-many.md), [ADR-0010](0010-optimistic-concurrency.md), [ADR-0011](0011-criteria-queries.md) and [ADR-0012](0012-hosting.md).
- **Column-model amendments:** ADR-0004/0007/0010: tenant-qualified UPDATE/DELETE check affected rows even without a version; ADR-0006: tenant validation precedes tracked native-entity materialization; ADR-0011: activate the mandatory-filter render seam; ADR-0012: resolve the core tenant port per scope.
- **Evidence:** worktree at `fbcd2c2`; both `AnalyzerReleases.Unshipped.md`; current `SessionFactory`, `DatabaseProvider`, `EntityShape`, `IEntityPersistence`, `EntityTracker` and `SessionConnection`. NHibernate 5.7.1 source and its filter manual are cited below. No new executable NHibernate multi-tenancy observation is claimed.

## Status of each decision

**Accepted and implemented, the column model:** Decision 1 (tenant at open, the resolver port and
the opening policy), Decisions 4 to 8, Decision 9 (hosting), Decision 10 and the column rows of
Decision 11. In short:

- A mapped `TenantId` makes an entity tenant-owned; an unmarked mapping is **global**, never
  implicitly isolated. A session's tenant is fixed when it opens. An explicit global session
  refuses tenant-scoped trackers, criteria and native `AddEntity` (Decision 1).
- Admission (Add, or Delete of an instance the session never saw) fills an unset tenant and
  refuses another one; everything else only verifies (Decisions 4 and 6).
- Every generated read binds the session's tenant: Get, criteria List/UniqueResult/Count, lazy
  references, collection loads and delete cascades. Returned rows are guarded before any identity
  or staging lookup (Decision 5).
- UPDATE and DELETE bind the session's tenant last and check the rows they affect, with or without
  a version (Decision 6).
- Native scalar/DTO SQL and ExecuteUpdate stay unfiltered; a native entity result must carry the
  tenant column and passes the row guard (Decision 7).
- Hosting resolves the scoped `ITenantResolver` once per scope through a registration it owns, and
  fails closed without one (Decision 9).

The isolation is exercised by a scripted driver and by shared PostgreSQL scenarios, under JIT and
Native AOT, whose tables use `(tenant_id, id)` primary keys, overlapping identifiers and
tenant-qualified composite foreign keys (Decision 11). No NHibernate parity execution is claimed;
the deviations are listed under "Deviations from NHibernate".

**Accepted and implemented, database/schema routing (slice C2b, 2026-12-08):** the routing part of
Decision 1, Decisions 2 and 3, the routing part of Decision 9 and the routing rows of Decision 11.
In short:

- `TenantIsolation.Database(IMultiTenancyConnectionProvider)` resolves each tenant session's
  `DatabaseProvider` once, at `OpenSession(tenant)`, refuses it unless it shares the template's
  dialect and binder **instances**, and takes the write executions probed for that provider. The
  factory's provider is the compilation template and the provider of explicit global sessions,
  never a fallback (Decisions 1 and 2). `TenantRoutes` is an immutable registry of routes.
- `Torpor.Npgsql.MultiTenancy`: `PostgreSqlSchemaName` is one validated, quoted identifier and
  `NpgsqlTenantSchema.CreateDataSource` builds a tenant schema's pool with the search path
  `pg_catalog, "<schema>", pg_temp`, refuses `No Reset On Close=true`, and verifies the schema on
  the route's first physical connection (Decision 3).
- Hosting composes routing through `TorporOptions.TenantIsolation` or
  `TorporOptions.TenantConnectionProvider` (Decision 9).

What the implementation changed or made precise against the earlier proposal is listed in
"Implementation checkpoint, slice C2b" below. Shared-pool manual `search_path` switching remains
**not implemented and not authorized**.

## Implementation checkpoint, slice C2b: routing (2026-12-08)

**Amendments to the proposal, found while implementing it:**

1. **Reserved schema names.** Besides blank, NUL and the 63-byte UTF-8 limit, `PostgreSqlSchemaName`
   refuses `$user` (a search path expands it to the session user *even when quoted*, as PostgreSQL's
   own default `"$user", public` shows) and every name starting with `pg_` (reserved for system
   schemas; `"pg_temp"` would alias the temporary schema). The name is never trimmed or case-folded.
2. **`Options` cannot carry a search path.** A connection string whose `Options` set it (`-c
   search_path=...` or `--search-path=...`) is refused early, together with `No Reset On
   Close=true`; a mere mention of the word is not. The comparison of the effective search path on
   the first connection covers whatever that early check misses. Both are checked after the
   application's builder callback ran, and the route's search path is assigned last.
3. **"Once per route" is "once per route after the first success".** The check runs in Npgsql's
   physical connection initializer, in the flavour (sync or async) of the open that created the
   physical connection. Physical connections that open while the first check is still in flight
   check too (at most the pool size, once); no gate is held across the I/O. A failed check is not
   remembered: it fails that open, and the next physical connection checks again, so creating the
   schema or granting USAGE repairs the route without a restart. The check also compares the
   connection's effective `search_path` with the configured one, which catches a proxy that drops
   start-up parameters. The initializer slot belongs to the route: one registered by the
   application's callback is replaced.
4. **Only the slim builder.** `CreateDataSource` configures an `NpgsqlSlimDataSourceBuilder`, the
   Native AOT-safe builder; there is no overload for the reflection-capable `NpgsqlDataSourceBuilder`.
   An application that builds a schema data source by hand bypasses these checks: nothing in
   `NpgsqlProvider.Create` can tell.
5. **DDL must name its schema.** With `pg_catalog` first on the search path, an unqualified
   `CREATE TABLE` on a route connection targets `pg_catalog` and fails. Provisioning runs elsewhere,
   with qualified names or its own `SET search_path` (the scenarios and the sample do the latter).
6. **What the port throws.** `ResolveProvider` exceptions reach the caller of `OpenSession`
   unchanged; they are not wrapped. A null result and an incompatible route throw
   `InvalidOperationException`, as does `TenantRoutes` for an unknown tenant. Compatibility is
   reference identity of `Dialect` and `Binder` (the placeholder style belongs to the binder; one
   internal predicate, `DatabaseProvider.ExecutesSqlCompiledFor`, shared with `TenantRoutes`), checked
   before the capability probe, so a refused route creates no connection object at all.
7. **Vocabulary.** `TenantIsolation.Strategy` is a read-only `MultiTenancyStrategy` (`None`,
   `Column`, `Database`). NHibernate's enum has None and Database; Column is Torpor's name for the
   shared-table model. The strategy is derived from how the options were created; there is no
   setter and no strategy/provider combination to get wrong.
8. **The per-provider execution memo** is no longer debt: every routed opening asks it. Its value is
   now published for a lock-free read; only the first use of a provider takes the lock.
9. **Hosting.** A registry that exists before the container is assigned as
   `TenantIsolation.Database(registry)`, which cannot capture a scoped service by construction.
   `TorporOptions.TenantConnectionProvider` builds it from the root services instead; those services
   refuse `ITenantResolver`, `ISession` and `IStatelessSession` (alone or as an enumerable, keyed or
   not; the stateless session since ADR-0033, slice 5) and the scope factory, and hand out themselves when asked for the service provider. That guards against the
   obvious mistakes, not all: the application's concrete resolver type, or a singleton that itself
   depends on a scoped service, is the container's to catch (`ValidateScopes`). Setting both options
   is refused at AddTorpor. The sample assigns its registry directly, the simpler path.
10. **A native session-level `SET search_path` lasts until the session releases its connection.**
    The schema is fixed for generated SQL only as long as trusted native SQL leaves it alone
    (Decision 7); `SET LOCAL` ends with its transaction. The reset on release is what protects the
    next session.

**Evidence** (test names are the real ones; the reds and mutations are in the slice report):

- Scripted drivers, one per route and one for the template (`TenantRoutingTests`,
  `TenantRoutesTests`): the route is resolved once per session and never again, also across several
  transactions and after the registry rotates; routed-only and routed-plus-column catalogs; an
  unknown, null, other-dialect or other-binder route fails with no connection created and no
  fallback; the route decides batching and failure classification; 64 concurrent and 100 repeated
  openings create one unopened probe connection per route; a route provider is collectable once its
  sessions and registry are gone.
- Schema names and pool configuration without a server (`PostgreSqlSchemaNameTests`,
  `NpgsqlTenantSchemaTests`): quotes, commas, dots and injection-shaped names stay one identifier;
  a connection-string-shaped name cannot set another keyword.
- Shared PostgreSQL scenarios, JIT (Testcontainers) and Native AOT (`scripts/test-npgsql-aot.sh`):
  `SchemaRouteScenarios` reuses **one backend** (asserted by pid, `Max Pool Size=1`) that an earlier
  session left with `SET search_path TO public` after autocommit, commit, rollback, a cancelled
  statement and a dispose inside a transaction, and proves the tenant search path before an
  autocommit scalar, a transaction's first statement, a reader, a single write and a batch, sync and
  async; a missing schema and a schema without USAGE are refused although `public` holds a decoy
  row; the check runs once for three physical connections; a terminated pooled backend is retired;
  a unique violation reaches the caller unchanged and its connection is reset afterwards.
  `TenantRoutingScenarios` seeds two databases and two schemas (one named with quotes, a comma, a
  dot and SQL-shaped text) with equal identifiers and runs Get, criteria, associations, native SQL,
  the tenant-bound native query and flushes on one compiled catalog, in and out of an explicit
  transaction; unknown and incompatible routes send nothing; each route batches as its own provider
  says; a global session reads the template; rollback and cancellation stay on the route.
- The Ordering sample runs a second host over a tenant database and two tenant schemas.

**Not proven, stated so nobody assumes it:**

- A reset that fails for a reason other than a dead backend. Npgsql sends the reset with the next
  statement of the reused connection; the scenario proves that a terminated backend is retired and
  never runs a statement with the foreign search path, not every possible reset failure.
- A write whose outcome is unknown (backend lost mid-flush) on a route, combined with the reset.
  The outcome classification is the route provider's classifier, unchanged from ADR-0004, and the
  session never reuses a broken connection; no routed scenario kills a backend mid-flush.
- Multi-host data sources, connection poolers between driver and server (PgBouncer), and drivers
  other than the pinned Npgsql 11.0.0.
- A server that changes under a verified route (failover or restore to one without the schema or
  the grant): the check is not repeated after its first success. With `pg_catalog` first and no
  `public`, the expected symptom is "relation does not exist", not another tenant's rows.
- The shared scenario `AFirstOpenTheServerRefusedIsRetriedByTheNextOperation`, which predates this
  slice, still needs `Database` in `TORPOR_TEST_PG` (the blind review ran the AOT script without
  it); the routing scenarios do not.
- Concurrent first opens of one schema route: the "at most the pool size" bound is by construction,
  not by a timing test.
- Costs. See [benchmark note 0008](../benchmarks/0008-tenant-routing-unmeasured.md).

## Context

A worker or Native AOT CLI needs one tenant per unit of work, without depending on HTTP or DI.
The plan requires both physically separated tenants and shared tables with `tenant_id`. A missed
filter on Get, a lazy load or a cascade is as serious as a missed filter on criteria. A query-only,
optional visibility filter is not enough.

Today `SessionFactory` freezes one catalog and one provider, including a provider-specific write
execution factory. `SessionConnection` opens lazily and never reconnects after its opened connection
breaks. Generated persistence owns member conversion; `EntityShape` owns physical ordinals.
Criteria already caches by `CriteriaRenderContext`, with a documented seam for mandatory predicates.
Native SQL bypasses the AST and may return entities through the same staged tracker as criteria.

The design must keep mappings shared, tenant values out of SQL text and shared cached bindings,
and generation/static dispatch AOT-safe. It does not provide authorization, migrations, row-level
security, distributed transactions or an ignore-filter administrative session.

## Decision 1: immutable tenant-at-open ports in the core

Use NHibernate's tenant-at-session-creation model, with small core ports in
`Torpor.Sessions.MultiTenancy`. Both are implemented:

```csharp
public interface ITenantResolver
{
    TenantIdentifier ResolveTenant();
}

public interface IMultiTenancyConnectionProvider
{
    DatabaseProvider ResolveProvider(TenantIdentifier tenant);
}
```

`TenantIdentifier` is a `readonly record struct` with a private constructor, `Guid Value`, and a
validating `From(Guid)` factory and a shared `IsValid` predicate. `Guid.Empty` and `default(TenantIdentifier)` are invalid, checked
at every opening/resolution boundary. Equality is Guid equality. It is not a connection string,
schema name or a domain reference, and has no implicit conversion from Guid. The separate name
avoids confusion with the mapping DSL's `TenantId`. Guid/uuid is the initial canonical representation:
stable, bounded and independent of collation; arbitrary tenant-key types are deferred rather than
introducing an object bag, reflection or unbounded generic runtime conversion.

The implemented `SessionFactory.OpenSession(TenantIdentifier tenant)` and read-only
`ISession.TenantIdentifier` (`TenantIdentifier?`, null only for a non-tenant session). There is **no
setter**, `SetTenant`, ambient AsyncLocal or tenant switching, even before the first query. A manual
caller uses `factory.OpenSession(resolver.ResolveTenant())`; the factory does not retain a scoped
resolver. Opening fixes the tenant and route once; lazy connection acquisition does not resolve again.
The resolver is synchronous and performs no database I/O; an application needing asynchronous tenant
lookup completes that lookup before opening the session or resolving its DI scope's session.

`SessionFactory.Create(provider, register, tenantIsolation)` accepts immutable `TenantIsolation.None`
or `TenantIsolation.Column`. The existing two-argument overload uses None; a mapped TenantId still
activates column isolation automatically. Explicit Column requires tenant-at-open even with only
global mappings. The frozen opening policy owns parameterless, tenant and explicit global opening;
each returns tenant/provider/write executions. SessionFactory only constructs the session from that
result and makes no provider-selection decision. The internal loader session port explicitly exposes
the fixed tenant; tracker creation never downcasts it to the public ISession.

The public option is named `TenantIsolation`, not `MultiTenancy`: the latter repeated its namespace
(`Torpor.Sessions.MultiTenancy.MultiTenancy`). This rename and the `tenantIsolation` parameter rename
are pre-release public breaking changes with no compatibility shim.

`TenantIsolation.Database(connectionProvider)` selects routing: the provider's presence defines it,
instead of a writable enum plus nullable-provider combination. `TenantIsolation.Strategy` exposes
the read-only `MultiTenancyStrategy` (None, Column, Database) the options were created with.

| Factory configuration | Parameterless OpenSession | OpenSession(valid tenant) |
|---|---|---|
| None, no TenantId mapping | Existing non-tenant behaviour | Refuse: configuration supplies no isolation mechanism |
| None, at least one TenantId mapping | Refuse before session/connection creation | Fixed provider, automatic column isolation |
| Column, with or without TenantId mappings | Refuse before session/connection creation | Fixed provider, column isolation where mapped |
| Database, with or without TenantId mappings | Refuse before session/connection creation | Resolve and validate the route once, plus column isolation where mapped |

Absence, unknown tenant, an invalid resolver result or missing route throws `InvalidOperationException`
at session opening (invalid explicit arguments throw `ArgumentException`). Never fall back to the
factory provider, public schema or unfiltered reads. There is no ignore-filter API.
Administrative code uses explicit `OpenSession(TenantScope.Global)`, a Torpor addition, not an
NHibernate filter bypass. It permits global entities and native scalars/DTOs but refuses trackers,
criteria and AddEntity for tenant-scoped entities before I/O. In Database mode the global session
uses the template provider (for example listing global tenants), never a missing-tenant fallback.
Simply omitting the tenant must not grant access. An unmarked entity in a column-enabled catalog is explicitly
global, not automatically isolated: document this prominently, and keep association restrictions in
Decision 6. Opt-in means the application must map every tenant-owned entity.

**Reason:** this works without hosting, makes a session's identity namespace invariant and prevents
an absent request/message context from silently becoming an all-tenant operation.

## Decision 2: resolve a provider, share a compiled catalog, pool by route

`SessionFactory.Provider` is the compilation template and explicit global-session provider, not
the current tenant's provider or a fallback route in Database mode. Register, verify and freeze
the mapping catalog once. `ResolveProvider` returns an immutable `DatabaseProvider` whose data source
is application-owned and long-lived. A registry translates an authorized tenant identifier into the
configured data source; never construct a connection string by concatenating a caller's tenant input.
Unknown routes fail without SQL. Applications provision tenant databases/schemas and identical DDL.

All routes must use the template's same dialect and binder instances (including placeholder style);
validate compatibility at open before creating a session. Fail fast on a mismatch instead of mixing
cached SQL and parameters. The route may have its own batching and failure classifier. Create the
session's `WriteExecutionFactory` from the **resolved provider**, including its actual connection's
`CanCreateBatch` capability, not from the template. That capability probe creates/disposes an unopened
connection. Memoize WriteExecutionFactory by DatabaseProvider instance with a weak-key cache:
successful CanCreateBatch results are probed once per route, including concurrent opens, never per
OpenSession after success. A private per-provider holder serializes first use and publishes only after
Build succeeds; a throwing connection creation/capability/disposal probe is not cached and a later open
can retry. PublicationOnly was not chosen because it permits duplicate concurrent successful probes.
The existing WriteExecutionFactory already memoizes the capability by provider instance; routing must preserve it.
The memo is retained because routing reuses one provider across sessions, rather than building a new
factory per session. Its weak keys avoid keeping route providers alive; values retain no provider.
Routing is that caller: `DatabaseOpening` asks the memo on every tenant opening, and the published
value is read without the lock (checkpoint C2b, item 8).
No tenant database is contacted just to compile the catalog.
Models, ordinals, association graph, ranks and rendered SQL remain shared; the provider/connection,
tracker, bound tenant and execution strategy belong to the session.

Database-per-tenant pools are separate long-lived DbDataSources, not a new pool per OpenSession.
Schema-per-tenant initially uses one long-lived, schema-configured data source/pool per tenant too.
Resolvers do not dispose data sources; neither factory nor session takes their ownership. The
application bounds the route registry and total pool sizes and drains sessions before evicting a
route or disposing a data source. Torpor adds no unbounded tenant-to-factory/pool cache. Identical
providers may be deliberately shared for column-only tenancy; physical isolation requires distinct
database/schema configuration. Transactions never span routes; rotation affects new sessions only.

**Reason:** one compiled catalog is sufficient when every tenant has the same schema. Returning the
whole existing provider preserves driver ownership and capability contracts instead of adding a
second driver abstraction or assuming all tenants can use the template's batching.

## Decision 3: schema search_path is an adapter-owned, resettable connection policy

Prefer the Npgsql adapter's schema-specific data-source configuration: set its configured SearchPath
to `pg_catalog, "<tenant schema>", pg_temp`, built from a **trusted registry's single schema name**.
Names are validated (nonblank, no NUL, PostgreSQL identifier-length limit in UTF-8); quote one complete
identifier and double every embedded `"`. Do not split on dots/commas or accept a caller-supplied
search-path fragment. Use `NpgsqlConnectionStringBuilder`, not connection-string concatenation.
Do not interpolate identifiers as SQL value parameters. If an adapter uses `set_config` instead,
bind the fully quoted path as a value to `pg_catalog.set_config('search_path', parameter, false)`;
quoting and trusted lookup still apply because the server parses that value as a search-path list.

Use bare mapped table names, not per-tenant table strings; the same cached SQL resolves in the
selected schema. (2026-12-08: an entity mapped with `Schema(...)` is written qualified and so is not
routed: all tenants share that schema's table. See ADR-0002, "Amendment: schema-qualified tables";
whether routing should refuse it is open.) Verify existence and USAGE once per route (registry
build, first open or physical connection initialization), not per checkout/statement. This is a
configuration diagnostic, not isolation: PostgreSQL silently ignores nonexistent/inaccessible
schemas.
No public or `$user` fallback. `pg_catalog` is trusted; placing `pg_temp` explicitly last avoids its
implicit precedence for relations. Tenant schemas must not contain conflicting mapped names from
pg_catalog, and tenant users must not have CREATE rights on trusted schemas. Application-owned DDL
and least-privilege roles remain part of the deployment contract.

The configured path must be restored on every checkout **before** BeginTransaction, commands,
batches or readers. The once-per-route diagnostic may use a physical initializer. The schema is fixed for the whole
session, including several explicit transactions, autocommit and native SQL. `SET LOCAL` alone is
insufficient, since it ends at commit/rollback and does not protect autocommit loads. Preserve lazy
opening and sync/async I/O; never use sync-over-async.

Pooling requires verified Npgsql reset-on-close behaviour and restoration of the data source's
configured baseline on its next checkout. **No Reset On Close=true is forbidden for schema routes**;
validate that option in the adapter. Tests must check reuse after commit, rollback, cancellation,
dispose and native SQL that changed search_path. Reset must complete before the next tenant can run
a statement; deferring reset to checkout is allowed only if it precedes initialization/execution.
For any future shared-pool/manual-SET adapter, it must restore a safe baseline on release (after
transaction settlement) and reapply the tenant on every checkout; a failed reset must retire the
physical connection, never return it dirty to the pool. Keep cleanup separate from write-outcome
classification: a cleanup error must not turn a committed flush into a retryable pending write or
replace the original failure. Reject adapters that cannot guarantee this lifecycle.

This ADR chooses per-schema pools, **not shared-pool manual switching**, for the first implementation.
The optional set_config policy above is a contract for an adapter, not authorization to add a generic
core SQL callback. The Npgsql route must prove its checkout/reset contract before schema mode ships.

The [Npgsql connection-string reference](https://www.npgsql.org/doc/connection-string-parameters.html)
documents Search Path and warns that No Reset On Close leaks connection state (default false).
That configuration evidence is not an executed schema-pool isolation test; the checkout/reset tests
in Decision 11 remain required.

**Reason:** SQL parameterization alone cannot make an identifier list safe. Route-specific pools
avoid cross-tenant switching in one pool and keep driver reset details out of the BCL-only core.

## Decision 4: TenantId is a mapped, generated, immutable ownership column

`TenantId<TTenant>(string field)` and `TenantId<TTenant>(Func<TEntity, TTenant> property)` on
`ClassMapping<TEntity>`, returning `ColumnMapping<TTenant>` like Version/Field. `.Column(...)`,
`.DeclaredOn<T>()` and `.ConvertedBy<TConverter, Guid>()` work as appropriate. Default physical name
is **tenant_id**, regardless of member name; an override is allowed. At most one tenant member per
entity, one physical column in declaration order, distinct from key/version/component/association
columns. TenantId is the mapping itself; do not additionally map it with Field or Property.

```csharp
public sealed class OrderMapping : ClassMapping<Order>
{
    public OrderMapping()
    {
        Table("orders");
        Id<OrderId>("_id").ConvertedBy<OrderIdConverter, Guid>();
        TenantId<OrganizationId>("_tenantId")
            .ConvertedBy<OrganizationIdConverter, Guid>();
    }
}
```

Initial types: non-nullable Guid, or a non-nullable equatable single-column domain value object whose
explicit `IValueConverter<TTenant, Guid>` converts to/from the canonical uuid. Value-object factories
validate via FromProvider; a converter must round-trip the same nonempty Guid. Reject nullable types,
components, provider types other than Guid and converters with non-Guid/nullable provider types.
Reference value objects must be non-nullable and equatable; no reflection to infer constructors or
implicit operators. String/int/long tenant keys are deliberately not supported in this initial slice
(Decision 1); diagnostics name the supported forms. Existing accessibility/nullability/converter
diagnostics still apply. Private class fields remain invisible at build time: startup Verify probes
the exact accessor/type, including DeclaredOn. Do not invent an analyzer claim about unseen fields.
Immutability of a domain value object remains an application obligation, not a generator proof:
TORP0041 checks supported nullability, self-equatability and explicit canonical Guid conversion,
not setters or transitive reference-state mutation. Its message deliberately does not claim otherwise.

**Admission fills; nothing else does.** The session admits an instance it does not track in two
ways: Add, and Delete of an instance it never saw (Decision 6). Admission fills an unset member
(default Guid, default struct value object, or null reference value object) from the session tenant
using its column-local converter. A set member must represent the same tenant; reject another
tenant, never silently retag a detached entity. Converters never receive null, and default value
objects are detected before ToProvider; default is permitted only as an unassigned member until
admission fills it.

**One rule for a refusal: a refused Add or Delete tracks nothing and fills nothing.** Admission
runs in one order. Ownership is checked first, and the check never writes, so an entity of another
tenant is refused before its bags and loaders are adopted. An unset tenant passes that check only
if the value the fill would assign reads back as the session tenant, so a converter that breaks
its round trip is refused there too. The loaders are attached next, which can refuse the entity as
well (a list shared with another owner; a staged identifier is refused even earlier). The fill is
the last step and refuses nothing. The rule covers the attachment itself since 2026-12-08: the
generated `AttachLoaders` checks every collection (`CollectionAttachment.EnsureAdoptable`, which
refuses a list that is the bag of another owner and changes nothing) before it assigns any
reference loader or bag, so an entity with several collections whose later one is refused keeps the
domain's own lists and every loader it had. The check costs one type test per collection for an
added or unseen entity and none for a loaded one; the loader of each collection is looked up once
and held in a local, so the load path allocates nothing new (reasoned, not measured). An entity
without collections keeps its inlinable empty body.
Once an Add admitted the entity, the
fill is CPU-only, immediately observable and **kept whatever a later flush does**: a failed insert
does not roll it back in memory, as it rolls back no other in-memory state (ADR-0004). Revalidate
at insert binding, so domain mutation after Add cannot sneak into SQL.

An instance the session already tracks was admitted before, so a repeated Add fills nothing: a
tenant that was cleared since is refused, never refilled. Loaded/removed entities require a set,
matching tenant.
Validate ownership at Add/Load/Materialize/Publish admission, before association/cascade traversal
and when loaded entries are scanned at flush, even if Changes is empty. Do not revalidate identity
hits: admission guards keep foreign entities out, the session tenant is immutable, and the flush
scan catches tenant-only mutation without taxing every hit. Tenant-only
mutation must throw rather than silently do nothing. Refuse incompatible detached entities before
adopting their bags/loaders, so another session's state is not modified by a failed attachment.

`EntityShape` gains optional tenant-column metadata (`IsTenantScoped`, `TenantOrdinal`, validated
against existing columns and distinct from key/version), including canonical provider type metadata
(Guid initially); existing non-tenant factories remain valid.
Generated `<Stem>Columns.TenantId` (or the normalized mapped member's name) exposes the domain-typed
descriptor at that same ordinal and cached shape. It is queryable/orderable but never updatable.
`Changes` excludes the tenant ordinal; BindUpdate and syntax reject it in an update mask.

IEntityPersistence has two required static-abstract CPU-only ownership operations (accessor plus
local converter), so that a check cannot assign and the assignment cannot refuse.
`EnsureTenant(entity, Guid tenant, TenantAssignment assignment, string operation)` verifies and
never changes the entity. A tenant that is set must always be the session's, on the entity and on
every target it holds; `TenantAssignment` (flags) says only what is accepted while one is still
unset: `Verify` nothing, `AcceptUnset` an unset tenant on the entity (the check that precedes an
admission), `AcceptPendingTargets` a held target that was not admitted yet (Decision 6). Only Add
and a detached Delete pass anything but `Verify`. `FillTenant(entity, Guid tenant)` assigns the
session tenant to an unset member and leaves a set one alone; the session calls it only as the last
step of an admission. `TenantOperations` centralizes diagnostic names.
Collection members without Cascade.Persist, queued members checked before a load, and removed or
forgotten-owner traversal only verify: merely appearing in a collection cannot fill an unset tenant.
A new untracked child with an empty tenant in a non-Persist collection therefore fails closed with
`TenantMismatchException`, even where global `Cascade.None` would persist nothing and throw nothing.
The exception's remedy is specific to the path that raised it, each under its own `TenantOperations`
name: a collection that does not cascade Persist ("collection membership") tells the caller to
`session.Add(child)` first, to assign ownership explicitly; members queued on a collection that is
about to load ("queued collection membership") tell the caller to `session.Add(child)`, or to flush
when the collection cascades Persist, before loading it; a deleted or forgotten owner ("collection
membership of a removed owner") tells the caller to take the child out of the collection, because
adding a child of an owner that is going away cannot help; and a member a Persist cascade only
verifies ("persist cascade membership": already tracked, or in a collection that did not change)
carries no remedy, since it was admitted before and its ownership was altered afterwards. The
message omits the identifier clause when none is known (reader-row admission refuses a row before
reading its key). This is a deliberate deviation from ADR-0009's global no-cascade behavior, not
an existence probe or an implicit Persist cascade; it also applies to queued members verified before
loading and remove/forgotten traversal. Already owned matching children are verified without admission.
A Persist cascade admits an untracked child through Add **only inside Persist for a modified bag,
after all of that bag's back-references have passed**; that admission may fill it. A failed
back-reference check neither tracks nor fills children of that bag. Other collection members receive
Verify only when the child tracker is tenant-scoped. Non-tenant unmodified collections incur no
per-member standing or ownership walk; an explicitly deleted member retained there is not resurrected
by the next flush. The modified-bag-only cascade remains an intentional NHibernate deviation
(ADR-0009); tenant ownership verification does not broaden persistence admission.
Generated non-tenant bodies are empty. Row guards and
canonical tenant binding live in the core from EntityShape's tenant ordinal/provider type; later
string/long support must not change the generated contract. Choose a struct ownership policy at
tracker construction (NoOwnership/ColumnOwnership) as a generic parameter, JIT/AOT-specialized
like TColumns. Do not scatter if (_isTenantScoped) branches across tracker operations.
Use closed generic accessors/converters, not reflection or runtime MakeGenericType.
Every live entry is verified once per flush, including clean entries and cascade-admitted entries.
Cascade rounds share that scan; write selection/lookahead does not repeat it. PrepareWrite retains
its independent final guard so mutation after selection is still refused. The canonical Guid row
guard precedes key/staged lookup on every returned row; hydration does not repeat the same entity
ownership check. Staged publication still verifies entity ownership, because it is a later admission
boundary. These are structural changes, not measured performance claims.

`HasPendingWrites` is a pure lookahead: it does not reset or advance ownership verification state.
The explicit `VerifyStreamOwnership` preflight is a separate scan, not a flush: the autocommit stream
policy calls it before pending-write lookahead, verifying even clean ownership and preserving the
refusal of tenant-only mutation without I/O. It admits no collection members and runs no cascade.

**Reason:** ownership is relational metadata, like the key/version, not a user-removable criterion.
Domain value objects remain independent of Torpor runtime types and use the existing conversion port.

## Decision 5: mandatory predicate in every generated read, before paging

Every generated read of a TenantId-mapped entity adds `tenant_column = <bound session tenant>`.
This is independent of FlushMode, user predicates and explicit transactions. No client-side
filtering after paging, no merge of unflushed entities and no enable/disable filter surface.

| Path | Required isolation |
|---|---|
| Get/GetAsync miss | Key AND tenant; a foreign row is not found (null) |
| Get/GetAsync hit | Admission already validated ownership; no repeated check on hits |
| Criteria List/UniqueResult/Count, sync/async | `(user predicate) AND tenant`, including OR/NOT/empty IN and queries without Where; Count also filters |
| Lazy many-to-one | Target Get in the same fixed-tenant session; foreign target behaves as ObjectNotFoundException, no ownership disclosure |
| One-to-many load/Initialize/InitializeAsync | Child FK AND child's tenant, including staged materialization and queued additions |
| Delete-cascade loads, unseen owners, orphan traversal | Validate owner's tenant before any load; FK AND child tenant for every round; validate in-memory members before acting |
| Any future Torpor-built entity select/projection/stream | Must reuse the same mandatory predicate and execution binding; no new unfiltered route |

Activate ADR-0011's `CriteriaRenderContext` seam: render the user predicate first, then append the
tenant equality as a mandatory conjunction, then LIMIT/OFFSET. Bind in the same order. Count has
user terms and tenant but no paging. The tenant parameter index follows however many parameters
the user predicate used; do not reserve an index. Group `(A OR B) AND tenant`, not `A OR (B AND
tenant)`. Get/collection bind key/FK then tenant. UPDATE binds changed columns, optional next
version, key, optional old version, **then tenant**; DELETE binds key, optional version, then tenant.
INSERT stays physical-column order with the filled tenant member. Extend syntax and binding together;
Equality/Conjunction/ParameterReference already suffice, so no required dialect overload is added.

As defence in depth, verify a returned row's tenant **before** key lookup, staged deduplication,
hydration or returning an already tracked instance. Apply this to Load, Materialize and
MaterializeStaged, both OrderedColumns and native column maps, including duplicate keys. Wrong/NULL
ownership throws `TenantMismatchException` (Decision 6), never silently drops a row. This guard does
not replace the SQL predicate: Count and page cardinality still need server-side filtering.
The guard reads the column with `DbDataReader.GetGuid`: `EntityShape` permits only canonical Guid
tenant providers, including domain values converted locally to Guid, and Npgsql's uuid reader
supports that typed read in JIT and Native AOT. This is a provider contract, not proof for an
arbitrary provider; another canonical tenant type needs a typed, provider-aware read contract.

**Reason:** all loaders and criteria execute one unit of work, and identity-map short circuits must
not hide an incorrectly routed/mapped row. A missing predicate should fail an isolation test even
when the secondary row guard catches it.

## Decision 6: tenant-qualified writes and association ownership

UPDATE/DELETE use the **session** tenant in WHERE, never an entity's mutable current member. A
tracked entity's tenant must match its captured ownership and the session; tenant migration is not
an update operation. Include the tenant even for unversioned entities and detached Delete. Before
in-memory cascade operations, verify each owner/member and any already loaded many-to-one target.
An id-only foreign reference is not proactively selected at write time; its later load is filtered.

**A detached Delete needs only the identifier.** Delete of an instance the session never saw is an
admission (Decision 4): a tenant that is unset is accepted and filled from the session, so an
entity whose tenant has a private setter can be deleted by identifier without loading it. This is
safe because the DELETE binds the **session** tenant and checks the row it affected: an identifier
that belongs to another tenant affects no row, throws `StaleObjectStateException` and deletes
nothing, and a delete cascade of such an owner loads and deletes only the session tenant's
children, inside the transaction the stale owner delete rolls back. An instance that carries
**another** tenant is still refused with `TenantMismatchException` before any SQL, and a refused
Delete leaves the instance unfilled. A tracked entity keeps the stricter rule: its tenant must be
set and match.

**An identity conflict is reported as one.** Add and Delete compare the instance with the tracked
one before they look at ownership: another instance with the identifier of a tracked entity gets
the already-tracked or marked-for-deletion error, whatever its tenant holds, and is left as it was.

**The order of Add calls does not matter.** A loaded many-to-one target whose tenant is still unset
is a new entity that was not admitted yet (`item.PlaceIn(basket)` with a new `basket`, then
`session.Add(item)` before `session.Add(basket)`). Add therefore accepts such a target
(`TenantAssignment.AcceptPendingTargets`) and refuses only a target that carries **another** tenant;
it does not fill the target, which only its own admission may do. A repeated Add of a child that
is already tracked accepts the same pending target, so it does not matter how often the child is
added before its parent. Every `Verify` still refuses an unset target, so the rule is closed by the
flush ownership scan, which re-verifies each tracked entity and its loaded targets before any SQL:
by then an admitted parent was filled by its own Add, and a parent that was never added still has
no tenant and fails the flush with `TenantMismatchException`, with nothing written.

**A Delete that only takes back a pending Add is accepted** (owner decided 2026-12-08). An
instance added in this session and never flushed (`session.Add(item)` while its parent is not
added yet) can be deleted: Delete forgets it, issues no SQL and leaves it untracked exactly as the
tenantless path does. It writes nothing, so a target that still waits for its own Add is not an
obstacle, the same rule as for Add (`AcceptPendingTargets`); the instance's own tenant and a target
of **another** tenant are still refused. Add can follow: the child is admitted again, and the
parent's Persist cascade admits a child its bag still holds, as for any untracked child.
**A Delete that would issue a DELETE stays refused** when the child points at an unset target: a
detached child that was never added (the row is deleted by the session tenant, and a target
without an owner leaves nothing to check the child against), an instance whose detached Delete
was followed by an Add and so returns to that DELETE, and a loaded child. "A delete waits for no
Add" now applies to these; the parent is added, or the reference dropped, first.

Known mismatches or altered ownership throw a new `Torpor.Sessions.TenantMismatchException`, derived
from InvalidOperationException, naming entity type/identifier and operation without revealing the
other tenant's data. Refuse Add/Delete before tracking/attachment; a cascade validation error follows
ADR-0009's pre-write failure rules. This is distinct from a statement that simply finds no matching row.

For an executed UPDATE/DELETE of a tenant-scoped entity, **0 rows throws StaleObjectStateException**,
whether versioned or not. The message must allow "missing row, tenant or version no longer matches";
do not claim a version mismatch on an unversioned entity and do not query another tenant to discover
which case occurred. Key AND tenant AND optional version must all hold. The existing EntityType and
Identifier exception contract is retained. Negative row counts are provider contract violations
(InvalidOperationException), never success; recommend discarding the session as ADR-0010 does.
Non-tenant unversioned writes keep their existing silent zero-row behaviour.

Reuse ADR-0010 machinery: ChecksRows becomes versioned OR tenant-scoped (UPDATE/DELETE only),
HasVersioned becomes HasCheckedRows, and DatabaseProvider's affected-row remark includes tenant
writes. Any multi-write flush containing a checked UPDATE/DELETE must run in a transaction
and check each command's affected count before commit, even with Atomic batching; one aggregate
batch count is not enough. A single checked write can stay autocommit because zero rows changed
nothing. INSERT-only batching is unchanged. Reject an AtomicBatch receiving a checked write before
execution. Tenant-scoped multi-write UPDATE/DELETE leaves AtomicBatch for BatchInTransaction,
with one extra round trip (Npgsql batches BEGIN with commands; COMMIT is separate).
Preserve version advancement only after the whole flush succeeds.

A zero-row tenant write follows **ADR-0010 Decision 4**, not a newly invented discard rule: return
writes to pending, leave versions unchanged, roll back an implicit transaction, make an explicit
transaction rollback-only. Torpor does not automatically mark the session discarded solely for
StaleObjectStateException; the caller must dispose it and recover with a new session. Reads without
auto-flush can still return stale tracked state. Unknown outcomes/failed rollback/commit retain
ADR-0004's enforced discard rules. The Phase 4 plan summary's stronger wording is not a new contract.

For column tenancy, allow tenant-scoped many-to-one references to global entities (lookups).
Reject global-to-tenant ManyToOne and OneToMany at generator and factory validation. Scoped edges
use canonical uuid ownership. Entirely global edges remain valid; cross-tenant associations are
unsupported. Global sessions cannot traverse into scoped entities.
Catalog compilation also rejects an association that uses its owner's tenant column as its foreign
key. It compares the two names **exactly**, the one rule by which a shape resolves its key, version
and tenant columns: a table cannot declare two columns that differ only in letter case
(`EntityShape.Create`, TORP0026), so no other spelling of the tenant column can be one of its
columns.
For physical-only tenancy, associations are naturally in the same route, but an unmarked detached
object's original route cannot be inferred: applications must not transplant such objects across
tenants. Native SQL and application-created objects are not proof of authorization.

Hand-written DDL must enforce NOT NULL tenant columns and tenant-consistent FKs (for example
`FOREIGN KEY (tenant_id, order_id) REFERENCES orders(tenant_id, id)` with a corresponding unique
constraint). Globally assigned ids can remain the primary key. Composite database keys are not a
new composite-id mapping feature here. Without tenant-qualified FKs, a child may persist an id-only
foreign reference to another tenant and only discover it on load. Filters do not replace database
integrity or protect against raw SQL/concurrent writers changing ownership. Client-assigned ids
colliding across tenants can reveal existence through unique violations: prefer generated ids or
tenant-qualified primary/unique keys together with the composite FK recommendation above.

**Reason:** affected-row checks refuse silent cross-tenant writes without existence probes that
could disclose another tenant, and transactional checked batches prevent committing unrelated writes.

## Decision 7: native SQL is not rewritten, but cannot poison tracked identity

`CreateSQLQuery` literals are the user's SQL, unchanged. Native scalar/DTO reads and ExecuteUpdate
have **no automatic tenant predicate or tenant row-count/version checks**. Native entity SQL is also
not rewritten, but AddEntity of a tenant-scoped entity must include the tenant column and passes
the mandatory row-ownership guard of Decision 5. Wrong-tenant rows cause an exception, not an
unfiltered tracked entity; absent tenant columns fail header validation even on empty results.
Guards run before an existing identity/staged hit, so equal ids cannot conceal a foreign row.
Outside explicit transactions failed entity queries drop their staged rows; inside one prior valid
rows may already be tracked, as ADR-0006 specifies. Native streams check every row before yielding;
materialization failures retain existing stream/session failure semantics, not a new rollback policy.

An explicit optional tenant parameter needs no special fragment or new binder API:

```csharp
var tenant = session.TenantIdentifier
    ?? throw new InvalidOperationException("A tenant is required.");

var query = session.CreateSQLQuery(
    $"SELECT * FROM orders WHERE tenant_id = {tenant.Value}"
);
```

Here the hole is the Guid provider value, always bound, never interpolated text. A repository can
encapsulate this pattern; merely passing a tenant parameter does not ensure the SQL uses it correctly.
Do not register the core TenantIdentifier as a domain conversion or make all native queries implicitly
tenant-aware. AliasToBean is still an untracked DTO path, even when TResult is a mapped entity.
Physical routing still chooses the connection for all native operations, but native SQL may name
another schema or change connection state where database privileges allow it. It is a trusted escape
hatch, **not a security sandbox**; schema reset is still mandatory on release/checkout.

**Reason:** arbitrary SQL cannot be safely parsed/reconstructed by this phase. Protect the identity
map while preserving ADR-0006's native SQL ownership and honest trust boundary.

## Decision 8: cache tenant structure, not tenant values

One session cannot contain tenant-scoped entities of different tenants; enforce admission and return
guards rather than changing every per-session dictionary to a composite key. Identical entity ids
in separate tenant sessions are independent. Staging belongs to the same immutable tenant as its
session, and publishing must retain ownership validation. Global entities remain global by mapping.

Criteria render-cache identity includes dialect identity, placeholder style and the **mandatory
filter's structural identity** (absence/presence, mapped shape/tenant ordinal and parameter layout).
Never reuse unfiltered cached SQL for a tenant-scoped rendering. Tenant Guid values are bound from
the executing session, not included in the text cache key or captured in a shared delegate/definition.
One cached filtered text can serve A and B safely. EntityStatements' Get/Delete/collection/update
mask caches similarly retain the tenant predicate and never store tenant parameter values.
Schema/database routing needs no schema in the SQL cache key because table names are bare and all
routes use the same render-compatible template; schema names must not enter cached table strings.

There is no second-level/result cache in this phase. Any future cache of data must key by catalog,
tenant and entity/query identity (and route generation if identifiers/routes are reused), not id
alone. Existing native header maps are structural column maps, not data caches; require the tenant
column and do not retain ownership values there.

**Reason:** sharing immutable metadata/rendering is safe; sharing tenant-bound entities/parameters
is not. Keying text by every tenant would add needless unbounded cardinality.

## Decision 9: hosting resolves the core tenant once per scope

`Torpor.Hosting` composes the same factory as manual code, for column isolation and for database
routing (`TorporOptions.TenantIsolation`, or `TorporOptions.TenantConnectionProvider` when the
registry comes from the container; checkpoint C2b, item 9). Applications register `ITenantResolver` scoped with explicit
AOT-safe factories. When a tenant-enabled scoped ISession is first resolved, resolve ITenantResolver
from **that scope**, call ResolveTenant once and open from the singleton SessionFactory. Do not capture
it in the singleton provider/factory callback. Missing resolver/tenant fails before opening; two
resolutions in one scope keep the same session/tenant, different scopes have independent sessions.
Public SessionFactory.RequiresTenant selects OpenSession() versus OpenSession(tenant).
`TorporOptions.TenantIsolation` is captured at AddTorpor and passed to SessionFactory.Create; its default
is TenantIsolation.None. Explicit Column requires the resolver even with only global mappings.
Non-tenant AddTorpor keeps working without any tenant resolver. Database route registries may be
singleton/thread-safe, but cannot capture a scoped resolver.

*Amendment (ADR-0033, slice 5).* `IStatelessSession` is registered scoped beside `ISession`, and the
scoped `ISession` no longer calls the resolver itself: the first resolution of **either** session
type in a scope resolves the tenant into an internal scoped holder (`ScopedTenant`), which both
read. What this decision promises holds unchanged: the resolver is taken from that scope and called
once per scope once it yields a valid tenant, a missing resolver or tenant fails before a session
opens, the same scope recovers when the tenant context is set after a failure (the holder keeps the
tenant, never a failure), and the root-provider guard applies whenever tenancy is active. What the
holder adds: the two sessions of a scope can never see two tenants; a resolver that asks the scope
for a session is refused with `InvalidOperationException` (before, `ISession` recursed without
bound); and the route is not part of what the holder keeps, since `SessionFactory` resolves it for
each session it opens (two route lookups for a scope that resolves both session types, about the
same tenant). After a route failure the scope keeps its tenant, so a corrected tenant needs a new
scope (before, the retry called the resolver again).

The worker populates an immutable scoped tenant context from an authorized message/job before ISession
resolution. Switching jobs/tenants requires a new scope. No ASP.NET type, middleware assumption,
reflection registration or root-provider lookup. Preserve ADR-0012's root-scope guard, DefaultFlushMode,
explicit registration and disposal/rollback semantics. With tenancy active the root guard always
applies, regardless of ValidateScopes. Startup validates mapping/strategy/resolver
registration contracts without resolving a scoped tenant or contacting every tenant database.

Descriptor validation runs on singleton SessionFactory creation (including host startup validation).
All unkeyed resolver registrations captured at `AddTorpor` must have Scoped lifetime. Keyed-only,
missing, singleton and transient registrations are refused, without constructing the resolver.
No `IServiceProviderIsService` probe is required: the captured descriptors establish this contract.
AddTorpor copies the last scoped descriptor to a private keyed scoped registration, supporting its
explicit factory or DI implementation type without custom reflection/activation. The public slot is
an alias, so public resolution (unless later shadowed) and Torpor share the scoped instance.
The captured descriptors, the key, the validation and the resolution live in one internal type,
`Torpor.Hosting.MultiTenancy.OwnedTenantResolver`; AddTorpor only composes it, and adopts the registration
even for a catalog that ends up not requiring a tenant (unknown until it compiles): an application
whose catalog is entirely global still has its public `ITenantResolver` descriptor replaced by the
alias to Torpor's keyed copy, which changes nothing observable but is not a no-op. Adopting only
under an explicit `TenantIsolation.Column` was considered and rejected: a mapped TenantId requires a
tenant under `None` too, which is known only when the catalog compiles, after the container can no
longer be changed. Without the owned key Torpor could not tell that the public slot stopped
yielding the validated resolver (a later `Replace` keeps the number of registrations), so that
configuration would either lose the fail-closed guarantee or lose automatic activation.
Adopting only when the factory requires a tenant was considered as well and left out, because
neither way of knowing that at AddTorpor keeps the contract. Running `register` on a probe catalog
at AddTorpor would register the mappings twice and eagerly, move mapping errors and start-up work
from factory creation to service registration (ADR-0012), and need a new public way to ask a
catalog whether it is tenant-scoped. Keeping the service collection and comparing its descriptors
when the factory is created would validate that collection, not the container: a container built
from a copy of it is not seen, so the resolver a scope yields would no longer be proven to be the
validated one. The ownership
relies on keyed services (`ServiceDescriptor.KeyedScoped`, `GetRequiredKeyedService`), so it needs
Microsoft.Extensions.DependencyInjection 8 or later, or a container that implements
`IKeyedServiceProvider`; a third-party container without keyed services is unsupported. Resolution
uses the private key, never the last public registration; "scoped before, singleton after" cannot
select an unvalidated singleton. That case also **fails closed**: before asking for the tenant, the
ISession factory compares the public `ITenantResolver` of the scope with its owned instance and throws
`InvalidOperationException` when they differ (a singleton, transient or another scoped registration
added after AddTorpor). Opening with the validated resolver while the application reads another one
would leave two tenant contexts in one scope, so the registration is refused instead of being silently
ignored; the later resolver is constructed by the container for the comparison but never asked for a
tenant. The singleton retains descriptors/key only, never a resolver instance.
Register the resolver before `AddTorpor` and all services before building the provider; later public
descriptor mutation cannot change either captured validation or Torpor's owned registration. Tenant context must be ready before the first scoped
ISession resolution; asynchronous lookup and authorization happen beforehand, not inside this port.

**Resolver factory (`TorporOptions.TenantResolver`, `Func<IServiceProvider, ITenantResolver>?`).**
The explicit alternative to the descriptor rule, for applications whose resolver must be replaceable
after AddTorpor (an integration-test host: `WebApplicationFactory.ConfigureTestServices` runs after
the application's own AddTorpor). Decided:

- **Called once per scope** with the scope's provider, when the scope first resolves `ISession`
  or `IStatelessSession` (the two share one tenant holder per scope, ADR-0033, Decision 6; the same
  moment as the registered path); the resolver it returns is asked for the tenant once.
  Not called for the root provider (refused first), for `TenantScope.Global` sessions, or by a
  catalog that does not require a tenant. Routing (`TenantIsolation.Database`) receives its tenant
  exactly like the registered path. The returned resolver is not registered in the container.
- **Source of the factory:** AddTorpor registers the options as `IOptions<TorporOptions>`
  (a copy of what `configure` produced) and the factory is read from there when the singleton
  factory is created and per scope, so `services.Configure`/`PostConfigure<TorporOptions>` applied
  after AddTorpor replaces it. Only this option is read late; every other option is still captured
  at AddTorpor, and a later override of them is not applied. Making all of them late-bound was
  not needed for the test-host case and would move the AddTorpor-time validation of the flush mode
  and isolation to first use.
- **Conflicts:** a factory and an unkeyed `ITenantResolver` registration made before AddTorpor are
  refused with an `InvalidOperationException` naming both, at AddTorpor when `configure` sets the
  factory and again at factory creation when an override introduces it. The refusal does not
  depend on whether the catalog ends up requiring a tenant. Picking one silently was rejected: it
  would leave an application's registered resolver (and its tenant context) unused without a sign.
  A test host therefore overrides a factory with a factory; to override a registered resolver
  the application moves to the factory.
- **Descriptor-order rule:** kept unchanged for the registration path (adoption, owned key, the
  public-slot comparison, and its failure message, which now also mentions the factory). The
  factory path reads no descriptor: a resolver registered after AddTorpor is then just an
  unrelated service that Torpor neither asks nor compares.
  The resolver the factory returns is not registered in the container, so application code that
  injects `ITenantResolver` may read a different tenant context than Torpor uses; the
  descriptor-order rule protects only the registration path.
- **Failures:** a factory returning null, or a resolver yielding an invalid tenant, fails the
  resolution with the existing "must resolve a valid tenant" `InvalidOperationException`. With a
  tenant-requiring catalog and neither a factory nor a registration, the existing "verifiable scoped
  ITenantResolver registration" failure remains (the message now names the factory too).
- AOT: no reflection; a delegate and `IOptions<T>`. `Microsoft.Extensions.Options` is now a direct
  package reference of Torpor.Hosting (already a transitive dependency of the generic host).

Hosted administrative/global work uses the registered factory explicitly; it does not omit a tenant
when resolving ISession and does not need to resolve the tenant port:

```csharp
var factory = services.GetRequiredService<SessionFactory>();

await using var global = factory.OpenSession(TenantScope.Global);
```

The caller owns this session's disposal and flush mode (TorporOptions.DefaultFlushMode applies only
to DI-created ISession). It permits global mappings/native scalar or DTO SQL and rejects scoped
trackers/criteria/AddEntity. Factory construction still validates resolver registration contracts,
but neither factory creation nor global opening calls ResolveTenant. There is no filter bypass.

**Reason:** hosting composes the core ports instead of owning tenancy, and a missing scope context
cannot silently open a system session.

## Decision 10: diagnostic allocation

TORP0041–0043 are implemented Torpor.Mapping/Error diagnostics, owned by the infrastructure generator.
Their allocation was checked against both release files at the initial evidence commit.

| Id | Rule |
|---|---|
| TORP0041 | Invalid TenantId type/converter: nullable, non-equatable value object, component, not Guid and not a single-column value object explicitly converted to non-nullable Guid |
| TORP0042 | More than one TenantId declaration for an entity |
| TORP0043 | Global-to-tenant ManyToOne or OneToMany; scoped-to-global many-to-one lookups are allowed |

Reuse TORP0002/0003 for constants/selectors; TORP0006/0026 for duplicate/case-colliding columns;
TORP0007/0008/0013 for base/member/settings checks; TORP0017/0019/0020 for accessibility,
blank names and unknown nullability; TORP0025 for nullable converter provider types; and TORP0040
for generated descriptor conflicts. No new
domain diagnostic: private-field correctness is startup Verify, not reflection or fabricated source
knowledge. Hand-registered catalog/shape validation supplies equivalent runtime guards before opening.

## Decision 11: implementation tests, mutation and sample

The table below is the acceptance matrix; its family labels are not claims of exact test names.
Column paths have scripted-driver and shared PostgreSQL JIT/Native AOT tests. Database/schema rows
are implemented by the scenarios the C2b checkpoint names.
Write each test first and record its actual name/failure, implement only after a meaningful red;
compiler failures alone are not runtime isolation evidence. Fake ADO.NET first, then shared
PostgreSQL JIT/Native AOT scenarios. Repeat applicable terminals/lifecycle scenarios sync and async,
all FlushModes, explicit/implicit transactions and autocommit; pre-cancelled calls must do no I/O.

| Test name/family | Required assertion |
|---|---|
| TenantIsRequiredAtOpen / InvalidTenantIsRejected / NonTenantFactoryIsUnchanged | Fail closed with no SQL; no implicit system session; existing non-tenant behaviour |
| TenantCannotChangeWithinSession / TenantResolverRunsOncePerScope | Immutable tenant and route, fresh tenant in a new scope, missing resolver and root resolution refused |
| DatabasePerTenantRoutesGetAndFlush / RoutesShareOneCompiledCatalog | Same ids in two databases, correct reads/writes/native connection; register/verify once; route-specific batching/classifier; unknown/incompatible route refused |
| SchemaPerTenantRoutesEveryOperation / PooledSchemaStateIsReset | Same ids in two schemas; current_schema/search_path and backend reuse checked; commit/rollback/cancellation/dispose/native SET/reset failure; no public fallback, missing/inaccessible schema refused |
| SchemaNamesAreQuoted / UnsafeSchemaPoolingIsRejected | Quotes, commas, dots and injection-shaped input stay one identifier; length/NUL validation; No Reset On Close rejected; no unquoted fragment/connection-string injection |
| InsertFillsTenant / ValueObjectTenantRoundTrips / ForeignTenantAddIsRefused | Unset member filled through local converter as the last step of admission; matching set member kept; mismatch refused; a refused Add or Delete fills nothing; an admitted Add keeps its fill after a failed flush; NULL/default on loaded rows refused |
| DetachedDeleteWithUnsetTenant / IdentityConflictPrecedesOwnership | A detached delete with an unset tenant deletes only the session tenant's row and is filled; another tenant's identifier is stale and deletes nothing; another non-empty tenant is refused before SQL; another instance with a tracked identifier gets the identity error |
| GetCannotReadAnotherTenant / TenantMutationIsRejectedAtFlush | Foreign id returns null; same ids across sessions independent; wrong-row admission guard; tenant-only mutation fails a clean flush, not a hit |
| GlobalSessionRefusesTenantEntities | Global entities/native scalars work; scoped trackers, criteria and AddEntity refused before I/O |
| CriteriaFiltersListUniqueAndCount / TenantPredicateSurvivesOrAndPaging | No Where, repeated Where, OR/NOT, empty IN, Count and all paging filter before cardinality; query branches/reuse bind tenant at execution |
| NewParentWithUnsetTenantIsAdmittedInEitherAddOrder / ReferenceToNeverAddedParentFailsClosedAtFlush | Child-then-parent and parent-then-child Add both flush with both tenants filled, also when the child is added twice first; a target that is never added fails the flush before any SQL and is not filled |
| LazyReferenceCannotLoadAnotherTenant | Foreign id-only FK throws ObjectNotFoundException without exposing target; valid hit/miss and disposed loader semantics preserved |
| CollectionLoadCannotReadAnotherTenant | FK collisions return only same-tenant children; InitializeAsync, queued adds, removed children, staging failure/duplicate keys |
| DeleteCascadeCannotLoadOrDeleteAnotherTenant | Uninitialized and unseen parent, grandchildren, initialized bags and orphan snapshots protected; foreign detached owner refused before loads/attachments; no foreign child DELETE |
| CrossTenantUpdateAndDeleteAreRefused | Tampered entity rejected pre-write; a row moved to another tenant gives 0 rows and StaleObjectStateException, with and without Version; foreign row stays unchanged |
| TenantCheckedBatchRollsBackEveryWrite / MissingRowCountIsRejected | Correct per-command counts, stale entity named, fresh writes rolled back, no versions advanced; Atomic checked-write invariant; negative count contract violation |
| NativeSqlRemainsUnfiltered / NativeTenantParameterIsBound | Literal SQL unchanged, scalar/DTO can return foreign data as documented, tenant hole is typed Guid; native writes have no automatic checks |
| NativeEntityRowsCannotPoisonIdentityOrStaging | Wrong tenant checked before same-key tracked/staged hit; missing tenant header fails even empty; late failure drops staged rows; native stream never yields foreign entity |
| RenderCacheKeepsMandatoryTenantFilter | Filtered/unfiltered structural contexts differ; A/B share text but have distinct parameters, named/positional placeholders and no tenant values in caches |
| TenantMappingDiagnostics / TenantMetadataCompilesUnderAot | Each diagnostic, inherited/private fields, Guid and value objects, overridden column, descriptor collision/visibility, manual metadata guards, static dispatch and 0 IL warnings |

Mutation gate: seed two tenants with identical FK/criteria values and a foreign-only id. Run the
named isolation test green, remove **only the Get tenant predicate** (leave the row guard intact),
assert the source actually changed, build the mutation with 0 errors, then run
GetCannotReadAnotherTenant. It must fail: returning a foreign row or throwing the secondary mismatch
guard instead of returning null both violate the Get contract. Also require a Count isolation test
to fail when its predicate is removed, since Count has no row guard. Save actual failing names/messages;
restore only the mutation, rebuild and rerun green. Never report compiler errors or stale binaries
as killed mutations (`tasks/lessons.md`). Exact Phase 6 review-fix evidence is recorded in the external report.

The implemented Ordering demonstration adds tenant-owned OrderNote in the hosted app's opt-in
registry. Original Customer, Order and OrderLine mappings and walkthrough expectations stay global
and unchanged. Resolver-authorized fresh scopes exercise note fill/isolation; composite DDL lives in
Ordering.Persistence. The shared PostgreSQL scenarios cover value objects, scoped associations,
orphan and unseen-owner delete cascades. Both scenarios and the walkthrough execute (not just publish)
through scripts/test-npgsql-aot.sh. After that walkthrough the app builds a second host whose
sessions are routed to one tenant database and two tenant schemas over the same mappings
(`TenantRoutingWalkthrough`, `PhysicalTenants`); it provisions and drops them itself, which needs
CREATEDB and CREATE on the database.

Implementation gates: `dotnet csharpier check .` exit 0; Release no-incremental solution build
0 warnings/0 errors; exact solution test totals; pack exit 0; scripts/test-npgsql-aot.sh exit 0 with
0 IL warnings. No reflection, suppressions, runtime expression compilation or benchmark authorization
is implied. The implementation and these review fixes change runtime/tests; routing shipped with slice C2b.

## Deviations from NHibernate

Source/manual evidence, checked 2026-12-07 (not new executable observations):

- [NHibernate 5.7.1 MultiTenancyStrategy](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/MultiTenancy/MultiTenancyStrategy.cs): None/Database; Schema and Discriminator are commented out, not supported strategy values.
- [IMultiTenancyConnectionProvider](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/MultiTenancy/IMultiTenancyConnectionProvider.cs): tenant configuration resolves connection access against the factory.
- [ISessionBuilder extensions](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/ISessionBuilder.cs): WithOptions-style builder uses Tenant(string/TenantConfiguration) before OpenSession.
- [AbstractSessionImpl](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/Impl/AbstractSessionImpl.cs): tenant configuration required when strategy is enabled, provider connection access chosen at creation, tenant identifier included in data CacheKey.
- [NHibernate filter manual, chapter 20](https://nhibernate.info/doc/nhibernate-reference/filters.html): named class/collection filters, disabled by default, EnableFilter/SetParameter/DisableFilter; many-to-one application can be disabled with use-many-to-one.

`[Filter]`/`[FilterDef]` are attribute-mapping vocabulary supplied by NHibernate's mapping ecosystem,
not proof of a mandatory tenant discriminator in NHibernate core. Compare their named-condition
semantics with the manual's XML/class/collection filters; this phase adds neither attributes nor a
general Filter DSL. No claim is made here that ordinary NHibernate filters uniformly protect Get,
every association, insert or write. Such a blanket parity claim requires executable probes.

| Topic | NHibernate 5 | Torpor | Reason |
|---|---|---|---|
| Physical routing | MultiTenancyStrategy.Database and IMultiTenancyConnectionProvider | The port returns the existing DatabaseProvider, validated against the template at opening | Reuse ADO.NET data-source/dialect/binder ownership and AOT contracts |
| Tenant value/opening | String/TenantConfiguration, builder Tenant(...) | Validated Guid-backed TenantIdentifier, OpenSession(tenant), read-only session tenant | Bounded canonical uuid, no reflection/builder overhead or mutable context |
| Missing tenant in Database mode | Required by session creation source | Required for physical and column modes, no system-session bypass | Fail closed |
| Shared-table model | Named parameterized filters; Discriminator strategy not implemented in the cited enum | TenantId mapping with mandatory generated predicates and insert fill | Isolation cannot depend on remembering EnableFilter |
| Filter removal/scope | Disabled by default; attached to class/collection; many-to-one behaviour configurable | Non-removable for every tenant-scoped generated path, including Get/cascade/Count | Security invariant, not optional visibility |
| Updates/deletes | Ordinary filters are not treated here as ownership/version enforcement | Tenant WHERE, mandatory affected counts, existing stale exception | Refuse cross-tenant writes without leaking existence |
| Schema mode | No dedicated active Schema enum; connection provider can customize access | Database strategy with one schema-configured, reset-verified Npgsql pool per tenant | Same connection port, PostgreSQL-specific safety in adapter |
| Native SQL | Separate native SQL query-plan path in the cited source | Unchanged literals; tracked-entity tenant admission guard; scalar/DTO escape hatch | Preserve native SQL and identity-map invariants |
| Caches | Tenant identifier in data CacheKey in cited source | Structural text cache shared; future data caches must include tenant | Separate metadata/text from tenant data |
| Mixed global/scoped associations | General mappings/filters allow broader models | Scoped-to-global lookups allowed; global-to-scoped edges refused | Avoid global-owner/scoped-child leaks |
| New untracked empty-tenant child in a non-Persist collection | General inverse no-cascade behavior does not assign tenant ownership | TenantMismatchException; explicitly session.Add(child) before membership verification | Fail closed without widening cascade admission; ADR-0009's global None behavior is unchanged |

## Consequences

- The column model and the routing model are implemented and compose. Existing fully non-tenant factories stay unchanged.
  Mapping a TenantId makes tenant-at-open mandatory and changes unversioned zero-row write behaviour.
- The implementation changes public ISession/generated persistence contracts and metadata. Mark its
  breaking implementation/refactor commits `!`, including the TenantAssignment signature change and
  the split of the generated contract into `EnsureTenant` and `FillTenant`, which every hand-written
  persistence must implement too.
- No new SQL AST node/dialect Write overload is necessary. Generated static operations and explicit
  core/hosting registration keep Native AOT first; every implementation gate must prove 0 IL warnings.
- Tenant validation costs admission and clean tenant-scoped flush comparisons, not identity hits;
  ownership policies specialize away non-tenant work. Non-tenant generated operations remain empty.
  No performance claim is made without measurements.
- The per-statement autocommit stream ownership preflight and the per-flush ownership scan are each
  **O(entries)** in the visited trackers, including clean tracked entries (entry-table traversal also
  visits tombstone slots). These costs are **unmeasured** in JIT and Native AOT; see
  [benchmark note 0007](../benchmarks/0007-tenant-ownership-unmeasured.md). Repeated stream statements
  repeat the preflight; flush rounds share their verification progress. Neither scan admits members.
- The per-provider execution memo retains only successful builds. The first-use lock preserves one
  successful capability probe across concurrent callers, while a failed probe remains retryable.
  Only first use takes that lock; routed openings read the published value without it.
  Retained route providers are reused across sessions; the weak-key memo does not own their lifetime.
- TenantIsolation replaces the public MultiTenancy option type; Hosting exposes the same immutable
  option and isolates resolver resolution from later public registrations using its owned scoped key.
  An `ITenantResolver` registered after AddTorpor (a test override included) makes every scoped
  ISession resolution throw; overrides must be registered before AddTorpor, or replace
  `TorporOptions.TenantResolver` (Decision 9), which does not use the descriptor. The check costs one
  extra scoped resolution of the public port per session-opening scope on the registration path.
- Checked tenant batches add transactions; route-specific pools add operational memory/connection
  budgets. Operators own tenant DDL, registry authorization, least privilege, disposal and rotation.
- Raw SQL/DTOs, global unmarked mappings and physical-only detached objects remain explicit trust
  boundaries, not magically secured by the ORM. Row-level security can strengthen those boundaries
  but is outside this phase. Pinned today (RowSecurityScenarios): a table with an ordinary `tenant_id`
  column under `FORCE ROW LEVEL SECURITY` works when an explicit Torpor transaction starts with
  `set_config('app.tenant_id', ..., true)`; outside an explicit transaction the setting ends with its
  statement and a `Get` sees no row. Cross-tenant data movement uses separately authorized tooling.

## Open questions with recommendations

1. **Non-uuid tenant keys:** recommend Guid and Guid-converted value objects first. Add typed,
   explicitly registered string/integer canonical representations only with a real model and tests;
   do not relax into object/reflection or implicit string-to-Guid parsing.
2. **Shared schema pool:** recommend route-specific data sources initially. If pool counts become a
   measured problem, add an adapter-owned initialize/reset/retire lifecycle with cancellation and
   failed-cleanup probes before allowing shared-pool search_path switching.
3. **Global lookup associations:** scoped-to-global many-to-one is allowed now. Global-to-scoped
   references/collections remain forbidden; an omitted TenantId deliberately marks a global entity.
4. **Database-enforced isolation:** recommend tenant-qualified FKs now; PostgreSQL RLS is defence in
   depth for untrusted/raw access, with its own role/transaction/reset contract, not a substitute for
   Torpor-generated predicates and no-tenant refusal.
5. **Tenant movement/route rotation:** recommend no in-session retag/reconnect. Drain old sessions,
   rotate configuration for new opens, and use separately authorized tooling for movement.
6. **Enforced discard on stale writes:** recommend preserve ADR-0010's documented caller disposal
   rule in this phase; changing it must amend versioned and tenant writes consistently in another
   decision, not accidentally through tenancy alone.
7. **Executable NHibernate filter parity:** recommend small probes of Get, lazy references, bags,
   native AddEntity and writes during implementation before making additional parity claims. The
   source/manual facts above are sufficient for this ADR and are labelled as such.
8. **Replacing the hosted resolver after AddTorpor (test overrides, decorators):** decided and
   implemented 2026-12-08 (owner approved), see "Resolver factory" in Decision 9. A resolver
   registered after AddTorpor is still refused, and `WebApplicationFactory.ConfigureTestServices`
   still runs after the application's own AddTorpor, so a suite swaps the resolver with
   `services.PostConfigure<TorporOptions>` (or `Configure`) setting `TorporOptions.TenantResolver`.
