# ADR-0012: Generic-host integration

- **Status:** Accepted (2026-12-07), implemented in Phase 7 of `plans/developer-journey-8020.md`.
- **Date:** 2026-12-07
- **Builds on** [ADR-0004](0004-dialect-binding-and-runtime-contract.md): a session is one unit of
  work, owns its connection, and must be discarded after rollback or an outcome that may have
  diverged from the database.
- **Scope:** Phase 7 of `plans/developer-journey-8020.md`.
- **Amended by** [ADR-0028](0028-statement-observability.md): the core package now references
  `Microsoft.Extensions.Logging.Abstractions`, which brings
  `Microsoft.Extensions.DependencyInjection.Abstractions` transitively on net10.0. That is an
  abstraction package, not hosting: the rule below (no hosting dependency in the core, the core works
  without dependency injection) still holds.
- **Amended by** [ADR-0033](0033-stateless-session.md), Decision 6 (slice 5): `AddTorpor` also
  registers `IStatelessSession` as scoped, from the same singleton factory and under the same
  rules ("Decision 3" below); the scoped `ISession` reads its tenant from a per-scope holder shared
  with it.
- **Amended by** [ADR-0029](0029-schema-validation.md), Decision 8: the startup service of
  "Mapping verification" below also validates the database schema when the opt-in
  `TorporOptions.ValidateSchemaOnStart` is set, in the same `StartingAsync`; it is then registered
  even when `ValidateMappingsOnStart` is off.

## Context

Applications currently construct a `SessionFactory` and open and dispose every session by hand.
Workers, command-line applications and Native AOT services already have a natural unit-of-work
boundary in a Microsoft dependency-injection scope. Torpor needs to compose with that boundary
without assuming ASP.NET Core, discovering mappings by reflection, or changing session semantics.

The core `Torpor` package must not acquire hosting dependencies. The Npgsql adapter must remain
usable without Microsoft hosting. Hosting is composition, and therefore has a different dependency
direction and release surface from both packages.

## Decision 1: a separate `Torpor.Hosting` package

`Torpor.Hosting` is a new Native-AOT-compatible package. It references `Torpor` and only these
Microsoft packages:

- `Microsoft.Extensions.DependencyInjection.Abstractions`;
- `Microsoft.Extensions.Hosting.Abstractions`.

It does not reference ASP.NET Core, a concrete DI container, a database driver, or the full
`Microsoft.Extensions.Hosting` package. Keeping the integration separate means a core or adapter
consumer pays no hosting dependency, while generic-host applications get one explicit composition
root. The package targets the same frameworks and follows the same packaging conventions as
`Torpor`.

## Decision 2: `AddTorpor` is explicit and reflection-free

The public entry point is an extension on `IServiceCollection`:

```csharp
services.AddTorpor(
    services => NpgsqlProvider.Create(services.GetRequiredService<NpgsqlDataSource>()),
    OrderingMappings.AddTo,
    options => options.ValidateScopes = true
);
```

It accepts:

1. either the `DatabaseProvider`, or an AOT-safe `Func<IServiceProvider, DatabaseProvider>` that
   obtains it from configuration or another registered data source;
2. an `Action<MappingCatalog>` that explicitly registers generated mappings and conversions;
3. an optional `Action<TorporOptions>`.

The registration callback is the generated compiled-catalog seam already used by
`SessionFactory.Create`; hosting does not scan assemblies, activate mapping types, call reflection,
or add module initializers. `SessionFactory.Create` compiles and freezes the catalog when the
singleton is first resolved. The application continues to own and dispose the provider's data
source. Calling `AddTorpor` more than once on one service collection throws
`InvalidOperationException`; registration order must not silently replace the provider or catalog.

Arguments and options are validated before registrations are added. `TorporOptions` is copied into
an immutable internal configuration so later caller mutation cannot change the container. Invalid
options throw `ArgumentOutOfRangeException` from `AddTorpor`, rather than failing on the first
database use.

## Decision 3: singleton factory, scoped session

`AddTorpor` registers:

- `SessionFactory` as a singleton;
- `ISession` as scoped, opened from that singleton factory.

Resolving `ISession` twice in one scope returns the same unit of work. Different scopes receive
different sessions. The DI scope owns the session and disposes it at scope end; asynchronous scope
disposal reaches `ISession.DisposeAsync`. A session must never be captured by a singleton or shared
between scopes or concurrent operations.

Scope disposal does not commit. An undisposed transaction rolls back as part of session disposal,
and ADR-0004 remains authoritative: rollback discards the session; failed commit, failed rollback,
or an autocommit write with an unknown outcome also discards it. Hosting adds no retry, implicit
flush, commit-on-success, rollback suppression, or reuse of a discarded session. Applications put
one intended unit of work in one scope and explicitly commit or flush it.

*Amendment (ADR-0033, slice 5).* `AddTorpor` also registers `IStatelessSession` as scoped, opened
from the same singleton factory with the rules above: refused from the root provider, disposed by
the scope, and no `DefaultFlushMode` (it has no flush). A scope that resolves both session types
gets two sessions and two connections, with no shared transaction and no shared instances; a scope
that resolves neither creates nothing. In a tenant-enabled host both read one tenant, resolved once
per scope (ADR-0013, Decision 9).

`TorporOptions.ValidateScopes`, enabled by default, installs a small scope sentinel used by the
scoped session factory. With Microsoft.Extensions.DependencyInjection, it detects resolving
`ISession` from the root provider and throws before a session is opened. Another container may
inject a different `IServiceProvider`, so this guard makes no guarantee there; applications use the
container's own scope validation. `TorporOptions.DefaultFlushMode`, `Auto` by default, initializes
each scoped session; an undefined enum value is rejected with `ArgumentOutOfRangeException` before
any registration is added.

## Decision 4: generic host first

The package is designed for `IHost` and `IHostedService` composition. A worker creates a scope per
message or job; a command-line application creates a scope for its run. ASP.NET Core can consume the
same `IServiceCollection` extension, but no API names an HTTP request, middleware, endpoint, or web
host. The Ordering sample runs through `Host.CreateApplicationBuilder`; one `BackgroundService`
creates an asynchronous scope per walkthrough step, resolves the step, stops the application and
passes its exit code to `Program`, which uses `IHost.RunAsync`.

## Decision 5: reserve only the Phase 6 tenant seam

The plan names "the tenant resolver from Phase 6" in Phase 7, but Phase 6 is not implemented on this
branch. The resolver is deliberately deferred to Phase 6: its port belongs in the Torpor core first,
where it must work without dependency injection and define the tenant value, absence and failure
rules and how it selects a data source or schema while sharing one compiled catalog. Hosting will
resolve that core port per scope when it opens the session. Until then there is no tenant service
type and no claim of multi-tenant isolation.

## Consequences

- Generic-host applications get one conventional registration and one session per scope.
- The package remains Native-AOT-safe: every registration is closed and explicit, and mappings are
  supplied as ordinary generated code.
- Mapping verification happens before hosted services start: an `IHostedLifecycleService` resolves
  `SessionFactory` from `StartingAsync`. The lifecycle callback runs for every hosted service before
  any `StartAsync` callback, so registration order cannot let another service open a session first.
  `TorporOptions.ValidateMappingsOnStart` can disable this and is enabled by default. This startup
  service is why the package references `Microsoft.Extensions.Hosting.Abstractions`.
- The data source remains outside Torpor's ownership and must outlive the singleton factory and all
  scopes.
- Scope boundaries do not replace transaction boundaries. A successful scope disposal is not a
  commit signal.
- The tenant port intentionally waits for Phase 6 to define and implement its core semantics.

## Rejected alternatives

1. **Put `AddTorpor` in `Torpor` or `Torpor.Npgsql`.** This makes every core consumer carry hosting
   abstractions or makes hosting driver-specific.
2. **ASP.NET Core integration first.** Request-scoped naming and dependencies exclude workers and
   Native AOT command-line applications, the stated target.
3. **Assembly scanning for mappings.** Reflection and trimming annotations weaken Native AOT and
   duplicate the generated `TorporMappings.AddTo` registry.
4. **Transient sessions.** Two resolutions in one operation would create two identity maps and two
   units of work.
5. **Singleton sessions.** They are stateful, not thread-safe, own connections and transactions,
   and are discarded after rollback. Sharing one is incorrect.
6. **Commit on scope disposal.** Disposal commonly runs during exception unwinding; committing then
   can persist a failed operation and contradicts ADR-0004.
7. **Implement tenant routing in hosting before Phase 6.** The core cannot currently open a session
   against a per-scope provider while sharing its compiled catalog. Pretending otherwise creates an
   API that cannot enforce isolation.
