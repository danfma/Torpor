# Tenant routing — unmeasured

Phase 6 slice C2b (database and schema per tenant) adds work on paths nobody measured. No benchmark
was authorized or run for it, under JIT or Native AOT, and no throughput, allocation or
non-regression claim is made.

**Per routed `OpenSession(tenant)`** (non-routed factories do none of this):

- one `IMultiTenancyConnectionProvider.ResolveProvider` call; with `TenantRoutes`, one
  `FrozenDictionary<TenantIdentifier, DatabaseProvider>` lookup;
- two reference comparisons (dialect and binder against the template);
- one `ConditionalWeakTable` lookup of the route provider's write executions plus a volatile read
  of the published value. Only the first opening per provider takes a lock and creates (never
  opens) a probe connection to read `CanCreateBatch`.

Non-routed factories still call `WriteExecutionFactory.Create` once per factory; the change from a
lock on every call to a volatile read does not reach their sessions.

**Per schema route:**

- one extra round trip on the first physical connection (effective `search_path`, schema existence,
  USAGE), repeated only by physical connections that open while that first check is in flight, and
  after a failed check;
- one pool per tenant schema: its idle connections, its Npgsql data source and its timers. The
  application bounds the registry and the pool sizes; Torpor caches no pool.
- Npgsql's reset of a pooled connection before its next use, which schema routes make mandatory
  (`No Reset On Close=true` is refused). It is the driver's default, so it is not new work for an
  application that did not turn it off, but its cost per session is not measured here either.

**Hosting:** the connection-provider factory and its guarded service provider run once, when the
singleton factory is created. The per-scope cost is the routed opening above.

Future measurements should compare a routed and a fixed-provider opening with one unchanged
harness and predeclared runs, vary the number of routes (registry lookup, pool count) and the pool
size, and measure a session's first statement on a reused connection with and without the reset.
See [ADR-0013](../adr/0013-multi-tenancy.md), Decisions 2 and 3 and the C2b checkpoint.
