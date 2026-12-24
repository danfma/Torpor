# Multi-tenancy and routing

A session's tenant is fixed when it opens and never changes
([ADR-0013](../adr/0013-multi-tenancy.md)). Torpor offers two isolation models, which combine:

- **A tenant column**: tenant-owned tables carry a `tenant_id`; every generated read filters by
  the session's tenant and every write checks it.
- **A route per tenant**: each tenant's session runs on a database, or a schema, of its own.

A third setup keeps tenancy in the database: row-level security over a connection and a transaction
your code owns ([below](#a-session-over-your-own-connection-and-transaction)).

## A tenant column

Mark the tenant member with `TenantId`. An entity without one is global: it is never filtered.

```csharp
// samples/Ordering/Ordering.App/OrderNoteMapping.cs
internal sealed class OrderNoteMapping : ClassMapping<OrderNote>
{
    public OrderNoteMapping()
    {
        Table("order_notes");
        Id<Guid>("<Id>k__BackingField");
        TenantId(note => note.Tenant);
        Property(note => note.Text);
    }
}
```

```sql
-- samples/Ordering/Ordering.Persistence/Schema/orders.postgresql.sql
-- Tenant-owned notes deliberately allow equal identifiers in separate tenant scopes.
CREATE TABLE IF NOT EXISTS order_notes (
    id uuid NOT NULL,
    tenant_id uuid NOT NULL,
    text text NOT NULL,
    PRIMARY KEY (tenant_id, id)
);
```

- The tenant is a `Guid`, or a value object converted to one (TORP0041).
- `Add` fills an unset tenant with the session's and refuses another one with
  `TenantMismatchException`. `Add` and `Delete` of a tracked entity throw it too when its tenant was
  cleared or changed, or when a loaded reference of it points into another tenant. The domain never
  sets the tenant.
- Every generated read (`Get`, criteria, lazy loads, cascades) adds `tenant_id = <session's tenant>`,
  and checks every returned row. Every update and delete binds the tenant, and a row of another
  tenant affects nothing (`StaleObjectStateException`).
- A global entity cannot reference a tenant-owned one (TORP0043).

### Where the tenant comes from

Without a host, pass it when the session opens: `factory.OpenSession(tenant)`, with a
`TenantIdentifier.From(guid)`. `factory.OpenSession(TenantScope.Global)` opens a session for global
entities only; it refuses tenant-owned ones.

With `Torpor.Hosting`, register a scoped `ITenantResolver` **before** `AddTorpor`. Torpor asks it once
per scope, when the scope first resolves `ISession` or `IStatelessSession`; the two share that
tenant, so the sessions of one scope never see two tenants. The sample's resolver is filled by the worker
that authorized the job:

```csharp
// samples/Ordering/Ordering.App/ScopedTenant.cs
/// <summary>The worker's already-authorized job context, populated before session resolution.</summary>
public sealed class ScopedTenant : ITenantResolver
{
    private TenantIdentifier? _tenant;

    public void Authorize(TenantIdentifier tenant)
    {
        if (!tenant.IsValid || _tenant is not null)
        {
            throw new InvalidOperationException(
                "A scoped tenant must be valid and can be assigned only once."
            );
        }

        _tenant = tenant;
    }

    public TenantIdentifier ResolveTenant() =>
        _tenant
        ?? throw new InvalidOperationException("No authorized job tenant exists in this scope.");
}
```

```csharp
// samples/Ordering/Ordering.App/Program.cs
builder.Services.AddScoped(_ => new ScopedTenant());

builder.Services.AddScoped<ITenantResolver>(services =>
    services.GetRequiredService<ScopedTenant>()
);
```

```csharp
// samples/Ordering/Ordering.App/OrderWalkthrough.cs
await using var scope = scopes.CreateAsyncScope();
scope.ServiceProvider.GetRequiredService<ScopedTenant>().Authorize(tenant);
var session = scope.ServiceProvider.GetRequiredService<ISession>();
var note = new OrderNote(id, text);
session.Add(note);
Expect.That(
    note.Tenant == tenant.Value,
    "Add fills the authorized tenant on an order note."
);
await session.FlushAsync(cancellationToken);
```

In a web application the resolver reads the authenticated tenant of the request. It must answer
from data already authorized: Torpor trusts it. A resolver registered after `AddTorpor` is refused
when `ISession` or `IStatelessSession` is resolved. `TorporOptions.TenantResolver` is an alternative: a factory called
once per scope, which a test host can replace after `AddTorpor`.

`session.TenantIdentifier` returns the session's tenant (`null` for a session without one).

### Native SQL

Native SQL is not rewritten: a tenant-column session adds no predicate to `CreateSQLQuery` or a
`[Sql]` method. Bind the tenant yourself:

```csharp
// samples/Ordering/Ordering.App/TenantRoutingWalkthrough.cs
// The explicit tenant-bound native query (ADR-0013, Decision 7): the tenant is a bound
// uuid, never text. The unbound count agrees here only because the route holds one tenant.
var identifier = session.TenantIdentifier
    ?? throw new InvalidOperationException("A routed session always carries its tenant.");

var bound = await session
    .CreateSQLQuery(
        $"SELECT count(*) FROM order_notes WHERE tenant_id = {identifier.Value}"
    )
    .UniqueResultAsync<long>(cancellationToken);
```

A native **entity** result (`AddEntity`) must carry the tenant column, and a row of another tenant is
refused before it reaches the identity map.

## A database or a schema per tenant

`TenantIsolation.Database(routes)` sends each tenant's session to the provider of its route. The
mappings are still compiled once, against the factory's provider, which becomes the template and the
provider of explicit global sessions; it is never a fallback route. A tenant is always required.

The sample routes one tenant to a database of its own and two to schemas of the primary database:

```csharp
// samples/Ordering/Ordering.App/TenantRoutingWalkthrough.cs
// The primary data source is only the compilation template and the provider of explicit
// global sessions. The registry exists before the container, so it is assigned as is and
// cannot capture a scoped service; TorporOptions.TenantConnectionProvider builds one from
// the container instead, when the routes come from its configuration.
builder.Services.AddTorpor(
    NpgsqlProvider.Create(primary),
    catalog =>
    {
        OrderingMappings.AddTo(catalog);
        TorporMappings.AddTo(catalog);
    },
    options => options.TenantIsolation = TenantIsolation.Database(tenants.Routes())
);
```

```csharp
// samples/Ordering/Ordering.App/PhysicalTenants.cs
/// <summary>Builds the immutable registry the session factory routes with.</summary>
public TenantRoutes Routes() =>
    TenantRoutes.From(
        All.Select(tenant => KeyValuePair.Create(tenant.Identifier, tenant.Provider))
    );
```

Each route is a long-lived `NpgsqlDataSource` (one pool) the application owns, wrapped by
`NpgsqlProvider.Create(pool)`. For a database, build it from the tenant's trusted connection string,
never from the caller's input:

```csharp
// samples/Ordering/Ordering.App/PhysicalTenants.cs
// Connection strings are assembled with the builder, never by concatenating a tenant's input.
var pool = new NpgsqlSlimDataSourceBuilder(
    new NpgsqlConnectionStringBuilder(connectionString)
    {
        Database = _database,
    }.ConnectionString
)
    .EnableArrays()
    .Build();
```

For a schema, `NpgsqlTenantSchema.CreateDataSource` builds a pool whose connections start with the
search path `pg_catalog, "<schema>", pg_temp`, so the mappings' unqualified tables resolve in the
tenant's schema:

```csharp
// samples/Ordering/Ordering.App/PhysicalTenants.cs
var schema = PostgreSqlSchemaName.From(name);
var pool = NpgsqlTenantSchema.CreateDataSource(connectionString, schema);
```

- The schema is verified on the route's first physical connection (it exists, the role may use it).
  Creating schemas and tables stays with the application.
- `CreateDataSource` refuses a connection string with `No Reset On Close=true`: Npgsql resets a
  pooled connection's search path only when it resets the connection, so one session's native
  `SET search_path` would reach the next.
- A table mapped with `Schema("...")` is qualified, so it bypasses the route's search path: every
  tenant shares it.
- A tenant without a route is refused when its session opens. No connection is opened for a tenant
  until its session needs one.
- A column-tenant mapping keeps its tenant filter on top of the route.
- When the routes come from the container's configuration, set
  `TorporOptions.TenantConnectionProvider` to a factory that builds the registry from the root
  services, instead of `TenantIsolation`.
- An explicit global session runs on the template:

  ```csharp
  // samples/Ordering/Ordering.App/TenantRoutingWalkthrough.cs
  var factory = host.Services.GetRequiredService<SessionFactory>();

  await using var global = factory.OpenSession(TenantScope.Global);
  ```

## A session over your own connection and transaction

An application that enforces tenancy with PostgreSQL row-level security opens its own connection,
begins its own transaction and sets `app.tenant_id` in it. `factory.WithOptions()` opens a session
inside that transaction ([ADR-0018](../adr/0018-supplied-connection.md)):

```csharp
// tests/Torpor.Npgsql.Scenarios/SuppliedConnection/SuppliedConnectionScenarios.cs
private static ISession Supplied(
    SessionFactory factory,
    NpgsqlConnection connection,
    DbTransaction transaction
) => factory.WithOptions().Connection(connection).Transaction(transaction).OpenSession();
```

```csharp
// tests/Torpor.Npgsql.Scenarios/SuppliedConnection/SuppliedConnectionScenarios.cs
await using var connection = await OpenConnection(dataSource, api);
var transaction = await connection.BeginAsApplication(api);

await connection.SetTenantAsApplication(transaction, world.Mine, api);

var factory = RowSecurityFixture.Factory(dataSource);

await using (var session = Supplied(factory, connection, transaction))
{
    var own = (await session.Get<LedgerEntry, Guid>(api, world.Own))!;

    // ...

    session.Add(new LedgerEntry(world.Added, world.Mine, "added"));
    own.Annotate("changed");

    var doomed = (await session.Get<LedgerEntry, Guid>(api, world.Doomed))!;

    session.Delete(doomed);
    await session.Flush(api);

    // The application's own SQL, on the same transaction, after Torpor's flush.
    await connection.InsertOutboxAsApplication(transaction, world.Outbox, api);
}

await transaction.CommitAsApplication(api);
```

(`SetTenantAsApplication` runs `SELECT set_config('app.tenant_id', $1, true)` on the application's
transaction; `BeginAsApplication`, `InsertOutboxAsApplication` and `CommitAsApplication` are plain
Npgsql calls of the test.)

- Torpor never opens, commits, rolls back, closes or disposes what it did not create.
  `BeginTransaction()` on such a session throws.
- **Disposing the session never writes.** Flush before the commit, in every flush mode. Before
  committing, refuse the commit unless `session.State == SessionState.Open` and
  `!session.IsDirty()` ([sessions](sessions.md#session-state)).
- **After a failed flush or a failed driver call the session is faulted: discard it and roll back.**
  PostgreSQL may have aborted the transaction (Npgsql's commit of an aborted transaction reports
  success and commits nothing), or part of the flush may be applied.
- **After you roll your transaction back, discard the session, even when the flush succeeded**: its
  snapshots describe writes the database no longer holds
  ([ADR-0018](../adr/0018-supplied-connection.md), Decision 4).
- The connection must be open and own the transaction. A factory with `TenantIsolation.Database`
  refuses a supplied connection; with the column model, keeping `app.tenant_id` equal to the
  session's tenant is the application's job.
- Hosting's scoped sessions (`ISession` and `IStatelessSession`) always own their connection; open
  supplied sessions from the `SessionFactory` singleton.
- `OpenStatelessSession()` on the same builder takes the same connection and transaction. It
  never ends the transaction either. A failed driver call on a write or read, a write that finds no
  row, or a write whose outcome is unknown faults the session, so the application rolls back; a
  failure before the statement was sent and non-driver read errors (`ObjectNotFoundException`,
  hydration converter errors, `TenantMismatchException` on native SQL, `NonUniqueResultException`)
  do not ([sessions](sessions.md#failures-and-the-state-of-the-session)).

(The test calls the suite's `api` helpers; see the [guide's conventions](README.md#about-the-snippets).)
