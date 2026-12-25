# Getting started

This page sets up an application that reads and writes PostgreSQL through Torpor and publishes as
a Native AOT binary. The code is the Ordering sample (`samples/Ordering`), which CI publishes and
runs as a native binary (`scripts/test-npgsql-aot.sh`).

## The projects

Torpor keeps the domain free of persistence code
([specification §2](../specification.md#2-domain-model-and-isolation-persistence-ignorance)). The
sample has three projects:

| Project | References | Holds |
|---|---|---|
| `Ordering.Domain` | nothing of Torpor | entities, value objects, the domain's own `Reference<T, TId>` |
| `Ordering.Persistence` | `Torpor` (the runtime and its source generator) | mappings, converters, the session context |
| `Ordering.App` | `Torpor.Npgsql`, `Torpor.Hosting` | the host, the data source, `PublishAot` |

`Torpor.Npgsql` brings `Torpor` with it, and with it the generator and its build targets. All three
packages need .NET 10 or later.

The application project turns Native AOT on:

```xml
<!-- samples/Ordering/Ordering.App/Ordering.App.csproj -->
<PropertyGroup>
  <!-- Published as Native AOT once per framework: `dotnet publish -f <tfm> -p:PublishAot=true`. -->
  <TargetFrameworks>net10.0;net11.0</TargetFrameworks>
  <OutputType>Exe</OutputType>
  <!-- Published and run as Native AOT in CI (ci.yml job npgsql-aot, through scripts/test-npgsql-aot.sh). -->
  <PublishAot>true</PublishAot>
  <IsPackable>false</IsPackable>
  <!-- In a real application the Torpor package's targets add this (ADR-0006, Decision 7). -->
  <InterceptorsNamespaces>$(InterceptorsNamespaces);Torpor.Generated</InterceptorsNamespaces>
</PropertyGroup>
```

The `InterceptorsNamespaces` line is needed only because the sample references Torpor's projects,
not its packages. A package reference imports `build/Torpor.targets`, which adds it. Without it, a
`Transformers.AliasToBean<T>()` call fails to compile with `CS9137` (see
[CONTRIBUTING.md](../../CONTRIBUTING.md)).

The libraries declare themselves AOT-compatible, so the trim and AOT analyzers check them as they build:

```xml
<!-- samples/Ordering/Ordering.Persistence/Ordering.Persistence.csproj -->
<TargetFramework>net10.0</TargetFramework>
<IsAotCompatible>true</IsAotCompatible>
```

## An entity

An entity is a plain class. It can be `sealed`, its members need not be `virtual`, and its state
can live in private fields. Torpor writes those fields directly when it loads a row, through
generated `[UnsafeAccessor]` methods, so business rules in setters do not run on a load
([ADR-0001](../adr/0001-aot-member-access.md)). It needs a private parameterless constructor with
no side effects.

`IIdentified<TId>` is not Torpor's: it is an interface of the domain's own kernel, which its
`Reference<T, TId>` uses to read a loaded target's key ([references.md](../references.md),
[mapping](mapping.md#many-to-one-references)).

```csharp
// samples/Ordering/Ordering.Domain/Customers/Customer.cs
public sealed class Customer : IIdentified<CustomerId>
{
    private readonly CustomerId _id;
    private string _name;

    // PostgreSQL's xmin, set by the database on every write (ADR-0016). The table has no version column.
    private uint _rowVersion;

    public Customer(CustomerId id, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        _id = id;
        _name = name;
    }

    // Used only by hydration, which writes every mapped field afterwards.
    private Customer() => _name = "";

    public CustomerId Id => _id;

    public string Name => _name;

    /// <summary>Gets the row version the database gave the last write of this customer; changes whenever the row is written.</summary>
    public uint RowVersion => _rowVersion;

    public void Rename(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        _name = name;
    }
}
```

Fields that only Torpor writes look unassigned to the compiler (`CS0649`) and readonly-able
(`IDE0044`). The sample's domain project suppresses both, since it references nothing of Torpor:

```xml
<!-- samples/Ordering/Ordering.Domain/Ordering.Domain.csproj -->
<NoWarn>$(NoWarn);CS0649;IDE0044</NoWarn>
```

When the entities and their mappings are in one project, Torpor's analyzer suppresses these
warnings on the mapped fields itself ([suppressions](diagnostics-reference.md#suppressions)).

## A mapping

A mapping is a class named `<Entity>Mapping` that derives from `ClassMapping<TEntity>`. The
generator reads its constructor at build time and never runs it
([ADR-0002](../adr/0002-mapping-dsl.md)); a mistake is a build error (see the
[diagnostics reference](diagnostics-reference.md)).

```csharp
// samples/Ordering/Ordering.Persistence/Customers/CustomerMapping.cs
public sealed class CustomerMapping : ClassMapping<Customer>
{
    public CustomerMapping()
    {
        Table("customers");
        Id<CustomerId>("_id").ConvertedBy<CustomerIdConverter, System.Guid>();
        Field<string>("_name");
        Version<uint>("_rowVersion").Column("xmin").Generated(VersionGeneration.Always);
    }
}
```

[Mapping](mapping.md) covers every member kind.

For each assembly with mappings the generator emits an internal `TorporMappings` class whose
`AddTo` registers every mapping. Expose it to other projects with a one-line public wrapper:

```csharp
// samples/Ordering/Ordering.Persistence/OrderingMappings.cs
public static class OrderingMappings
{
    /// <summary>Registers every Ordering mapping.</summary>
    /// <param name="catalog">The catalog to register into, usually the one <c>SessionFactory.Create</c> passes.</param>
    public static void AddTo(MappingCatalog catalog) => TorporMappings.AddTo(catalog);
}
```

## The data source

Build the Npgsql data source with `NpgsqlSlimDataSourceBuilder`, which keeps Npgsql trimmable and
AOT-safe, and enable only what the application needs:

```csharp
// samples/Ordering/Ordering.App/Program.cs
// The slim builder keeps Npgsql trimming and Native AOT friendly.
await using var dataSource = new NpgsqlSlimDataSourceBuilder(connectionString)
    .EnableArrays()
    .Build();
```

- `EnableArrays()` is required as soon as a collection declares `BatchSize`, or a query uses
  `Fetch` or `Initialize` over several owners: those loads bind their keys as one array
  parameter. Without it a load of two or more keys throws `InvalidOperationException` naming the
  array.
  A flush that writes many links of a
  [many-to-many collection](mapping.md#many-to-many-collections) sends them as arrays, in one
  statement, only with it; without it the flush still works, one statement per link.
  It is also needed to bind an array in a native SQL hole or a `[Sql]` parameter
  (`= ANY(:ids)`).
- `EnableTransportSecurity()` for TLS, `EnableIntegratedSecurity()` for GSS or SSPI.
- A `jsonb` column needs nothing more: Torpor serializes documents itself
  ([ADR-0027](../adr/0027-jsonb-columns.md)).

The data source belongs to the application: dispose it after the last session.
`NpgsqlProvider.Create(dataSource)` pairs it with the PostgreSQL dialect and the Npgsql parameter
binder.

## Without a host

`SessionFactory.Create` compiles and verifies the mappings once. It sends nothing to the database.
Open one session per unit of work:

```csharp
// benchmarks/Startup/Startup.Torpor/Program.cs (the start-up benchmark)
await using var dataSource = new NpgsqlSlimDataSourceBuilder(StartupProbe.ConnectionString).Build();

var sessions = SessionFactory.Create(NpgsqlProvider.Create(dataSource), OrderingMappings.AddTo);

await using var session = sessions.OpenSession();

var order = await session.GetAsync<Order, OrderId>(OrderId.From(StartupProbe.OrderId));
```

A `SessionFactory` is thread-safe and lives as long as the application. A session is not
thread-safe: it is one unit of work, used by one flow at a time. Other overloads of `Create` take
the tenant isolation ([multi-tenancy](multi-tenancy.md)) and the diagnostics options
([observability](observability.md)).

## With the generic host

`Torpor.Hosting` registers the factory as a singleton, and `ISession` and `IStatelessSession` as
scoped ([ADR-0012](../adr/0012-hosting.md), [ADR-0033](../adr/0033-stateless-session.md)):

```csharp
// samples/Ordering/Ordering.App/Program.cs
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddSingleton(dataSource);
builder.Services.AddScoped(_ => new ScopedTenant());

builder.Services.AddScoped<ITenantResolver>(services =>
    services.GetRequiredService<ScopedTenant>()
);

builder.Services.AddTorpor(
    services => NpgsqlProvider.Create(services.GetRequiredService<NpgsqlDataSource>()),
    catalog =>
    {
        OrderingMappings.AddTo(catalog);
        Ordering.App.TorporMappings.AddTo(catalog);
    },
    // Compares the mappings with the database when the host starts (ADR-0029); off by default.
    options => options.ValidateSchemaOnStart = true
);

// The typed context is created per scope over the scope's session, which it does not own; the
// domain's port is one of its repositories.
builder.Services.AddScoped(services => new OrderingSession(
    services.GetRequiredService<ISession>()
));

builder.Services.AddScoped<IDraftOrders>(services =>
    services.GetRequiredService<OrderingSession>().Orders
);
```

The sample registers an `ITenantResolver` because one of its mappings is tenant-owned
([multi-tenancy](multi-tenancy.md)); an application without tenants leaves it out. The registration
is explicit, with no assembly scanning, so it stays AOT-safe.

A scoped service receives the scope's session and uses it. A scope that resolves both session
types gets two sessions on two connections, with no shared transaction and no shared instances,
and the same tenant; a job uses one or the other ([stateless sessions](sessions.md#stateless-sessions)). (`Expect` and `Report` are the
sample's own helpers: `Expect.Found` returns a value or fails when it is null, `Expect.That`
fails when a condition is false, `Report.Write` prints a step.)

```csharp
// samples/Ordering/Ordering.App/OrderWalkthrough.cs
public sealed class AnnotateOrder(ISession session, WalkthroughState state) : IOrderWalkthroughStep
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var order = Expect.Found(
            await session.GetAsync<Order, OrderId>(state.OrderId, cancellationToken),
            "Order not found."
        );

        order.Annotate("Leave at the front desk");

        await session.FlushAsync(cancellationToken);

        Report.Write("Annotated it and flushed");
    }
}
```

The options are the third argument of `AddTorpor` (`TorporOptions`):

| Option | Default | Effect |
|---|---|---|
| `ValidateMappingsOnStart` | `true` | compiles and verifies the mappings when the host starts |
| `ValidateSchemaOnStart` | `false` | compares the mappings with the database when the host starts ([migrations](migrations.md#schema-validation)) |
| `ValidateScopes` | `true` | refuses to resolve `ISession` or `IStatelessSession` from the root provider |
| `DefaultFlushMode` | `FlushMode.Auto` | the flush mode of each scoped `ISession` ([sessions](sessions.md#flush-modes)); a stateless session has none |
| `LogParameterValues`, `TraceStatementText` | `false` | [observability](observability.md) opt-ins |
| `TenantIsolation`, `TenantConnectionProvider`, `TenantResolver` | none | [multi-tenancy](multi-tenancy.md) |

## Publish as Native AOT

```sh
dotnet publish samples/Ordering/Ordering.App -c Release -f net10.0
```

The publish must end with no IL trimming or AOT warning. `scripts/test-npgsql-aot.sh` publishes the
sample and the PostgreSQL scenarios this way, fails on any IL diagnostic and runs both against a
throwaway PostgreSQL container; [CONTRIBUTING.md](../../CONTRIBUTING.md#run-the-sample) shows how
to run the sample by hand.

## Next

- [Mapping](mapping.md): columns, value objects, enums, documents, references, entity and element
  collections, and composite keys.
- [Sessions, transactions and flush](sessions.md).
- [Queries](queries.md).
