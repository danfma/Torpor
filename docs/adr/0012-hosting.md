# ADR-0012: Generic-host integration

- **Status:** Proposed
- **Date:** 2026-12-07
- **Builds on** [ADR-0004](0004-dialect-binding-and-runtime-contract.md): a session is one unit of
  work, owns its connection, and must be discarded after rollback or an outcome that may have
  diverged from the database.
- **Scope:** Phase 7 of `plans/developer-journey-8020.md`.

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
    NpgsqlProvider.Create(dataSource),
    OrderingMappings.AddTo,
    options => options.ValidateScopes = true
);
```

It accepts:

1. the `DatabaseProvider`, which carries the dialect, binder and `DbDataSource` connection factory;
2. an `Action<MappingCatalog>` that explicitly registers generated mappings and conversions;
3. an optional `Action<TorporOptions>`.

The registration callback is the generated compiled-catalog seam already used by
`SessionFactory.Create`; hosting does not scan assemblies, activate mapping types, call reflection,
or add module initializers. `SessionFactory.Create` compiles and freezes the catalog when the
singleton is first resolved. The application continues to own and dispose the provider's data
source.

Arguments and options are validated before registrations are added. `TorporOptions` is copied into
an immutable internal configuration so later caller mutation cannot change the container. Invalid
options throw `ArgumentException` from `AddTorpor`, rather than failing on the first database use.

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

`TorporOptions.ValidateScopes`, enabled by default, installs a small scope sentinel used by the
scoped session factory. It detects resolving `ISession` from the root provider and throws before a
session is opened. This makes the lifetime rule independent of whether the chosen container enables
its own scope validation. Applications may turn it off only for containers that provide an
equivalent guarantee. `TorporOptions.DefaultFlushMode`, `Auto` by default, initializes each scoped
session; an undefined enum value is rejected before any registration is added.

## Decision 4: generic host first

The package is designed for `IHost` and `IHostedService` composition. A worker creates a scope per
message or job; a command-line application creates a scope for its run. ASP.NET Core can consume the
same `IServiceCollection` extension, but no API names an HTTP request, middleware, endpoint, or web
host. The Ordering sample runs through `Host.CreateApplicationBuilder`, creates an asynchronous
scope, resolves its walkthrough and exercises the existing Native AOT script.

## Decision 5: reserve only the Phase 6 tenant seam

Phase 6 is not implemented on this branch, so hosting does not invent tenant selection semantics or
resolve a meaningless tenant for today's `SessionFactory.OpenSession()`. `TorporOptions` reserves an
optional `ITorporTenantResolver` service type. `AddTorpor` neither requires nor invokes it today.

Phase 6 will define the resolver's tenant value, absence and failure rules and how it selects a data
source or schema while sharing one compiled catalog. That phase may then consume the optional service
when opening the scoped session. Until then, registering a resolver has no behavioural effect and
there is no claim of multi-tenant isolation. The seam is a named DI capability only, not a partial
multi-tenancy implementation.

## Consequences

- Generic-host applications get one conventional registration and one session per scope.
- The package remains Native-AOT-safe: every registration is closed and explicit, and mappings are
  supplied as ordinary generated code.
- The factory is created lazily by DI. Mapping verification therefore happens on first resolution,
  normally at host start when the application validates or resolves its graph.
- The data source remains outside Torpor's ownership and must outlive the singleton factory and all
  scopes.
- Scope boundaries do not replace transaction boundaries. A successful scope disposal is not a
  commit signal.
- A tenant resolver registration is intentionally dormant until Phase 6 defines and implements its
  semantics.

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
