using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Ordering.Domain.Customers;
using Ordering.Domain.Orders;
using Ordering.Persistence;
using Torpor.Hosting;
using Torpor.Npgsql;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;

namespace Ordering.App;

/// <summary>
/// A database and a schema per tenant on a second host: one catalog compiled once, each scope's
/// session routed to the pool of its authorized tenant. The same identifiers are stored for every
/// tenant, in a tenant-owned note (routed and column-isolated) and in a global customer (isolated
/// by the route alone), and each tenant reads back only its own.
/// </summary>
internal static class TenantRoutingWalkthrough
{
    public static async Task RunAsync(
        string connectionString,
        NpgsqlDataSource primary,
        CancellationToken cancellationToken
    )
    {
        await using var tenants = await PhysicalTenants.ProvisionAsync(
            connectionString,
            primary,
            cancellationToken
        );

        var builder = Host.CreateApplicationBuilder();

        builder.Services.AddScoped(_ => new ScopedTenant());

        builder.Services.AddScoped<ITenantResolver>(services =>
            services.GetRequiredService<ScopedTenant>()
        );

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

        using var host = builder.Build();

        // Start-up compiles and verifies the mappings once; it opens no tenant database.
        await host.StartAsync(cancellationToken);

        var note = Guid.NewGuid();
        var customer = CustomerId.From(Guid.NewGuid());

        foreach (var tenant in tenants.All)
        {
            await using var scope = Authorized(host, tenant.Identifier);
            var session = scope.ServiceProvider.GetRequiredService<ISession>();

            session.Add(new OrderNote(note, $"note of {tenant.Label}"));
            session.Add(new Customer(customer, $"customer of {tenant.Label}"));
            await session.FlushAsync(cancellationToken);
        }

        Report.Write(
            "Stored the same note and customer identifiers for a database tenant and two schema tenants"
        );

        foreach (var tenant in tenants.All)
        {
            await using var scope = Authorized(host, tenant.Identifier);
            var session = scope.ServiceProvider.GetRequiredService<ISession>();

            await VerifyOwnRowsAsync(session, tenant, note, customer, cancellationToken);
            await VerifyRouteAsync(session, tenant, cancellationToken);
        }

        Report.Write(
            "Each tenant's fresh scope read only its own rows, on its own database or schema"
        );

        await VerifyRowsWithPlainNpgsqlAsync(tenants, primary, note, customer, cancellationToken);

        Report.Write(
            "Plain Npgsql found one note and one customer per route, and none in the template's schema"
        );

        await VerifyUnknownTenantAsync(host);
        Report.Write("A tenant without a route was refused when its scope resolved a session");

        await VerifyGlobalSessionAsync(
            host,
            await tenants.PrimaryDatabaseAsync(cancellationToken),
            cancellationToken
        );

        Report.Write("An explicit global session ran on the template database");

        await host.StopAsync(cancellationToken);
        Console.WriteLine("Tenant routing walkthrough completed.");
    }

    private static AsyncServiceScope Authorized(IHost host, TenantIdentifier tenant)
    {
        var scope = host.Services.CreateAsyncScope();

        scope.ServiceProvider.GetRequiredService<ScopedTenant>().Authorize(tenant);

        return scope;
    }

    private static async Task VerifyOwnRowsAsync(
        ISession session,
        PhysicalTenant tenant,
        Guid note,
        CustomerId customer,
        CancellationToken cancellationToken
    )
    {
        var loadedNote = await session.GetAsync<OrderNote, Guid>(note, cancellationToken);

        var loadedCustomer = await session.GetAsync<Customer, CustomerId>(
            customer,
            cancellationToken
        );

        Expect.That(
            loadedNote is not null
                && loadedNote.Text == $"note of {tenant.Label}"
                && loadedNote.Tenant == tenant.Identifier.Value,
            $"The {tenant.Label} tenant did not load its own note."
        );

        Expect.That(
            loadedCustomer?.Name == $"customer of {tenant.Label}",
            $"The {tenant.Label} tenant did not load its own customer."
        );

        var notes = await session
            .Query<OrderNote>()
            .Where(OrderNoteColumns.Id.Eq(note))
            .CountAsync(cancellationToken);

        Expect.That(notes == 1, $"The criteria count of the {tenant.Label} tenant was {notes}.");

        // The explicit tenant-bound native query (ADR-0013, Decision 7): the tenant is a bound
        // uuid, never text. The unbound count agrees here only because the route holds one tenant.
        var identifier = session.TenantIdentifier
            ?? throw new InvalidOperationException("A routed session always carries its tenant.");

        var bound = await session
            .CreateSQLQuery(
                $"SELECT count(*) FROM order_notes WHERE tenant_id = {identifier.Value}"
            )
            .UniqueResultAsync<long>(cancellationToken);

        var unbound = await session
            .CreateSQLQuery($"SELECT count(*) FROM order_notes")
            .UniqueResultAsync<long>(cancellationToken);

        Expect.That(
            bound == 1 && unbound == 1,
            $"Native SQL of the {tenant.Label} tenant counted {bound} bound and {unbound} unbound notes."
        );
    }

    private static async Task VerifyRouteAsync(
        ISession session,
        PhysicalTenant tenant,
        CancellationToken cancellationToken
    )
    {
        var database = await session
            .CreateSQLQuery($"SELECT pg_catalog.current_database()::text")
            .UniqueResultAsync<string>(cancellationToken);

        var searchPath = await session
            .CreateSQLQuery($"SELECT pg_catalog.current_setting('search_path')")
            .UniqueResultAsync<string>(cancellationToken);

        Expect.That(
            database == tenant.Database,
            $"The {tenant.Label} tenant ran on database {database}."
        );

        Expect.That(
            tenant.Schema is not { } schema || searchPath == schema.SearchPath,
            $"The {tenant.Label} tenant ran with the search path {searchPath}."
        );
    }

    private static async Task VerifyRowsWithPlainNpgsqlAsync(
        PhysicalTenants tenants,
        NpgsqlDataSource primary,
        Guid note,
        CustomerId customer,
        CancellationToken cancellationToken
    )
    {
        foreach (var tenant in tenants.All)
        {
            var qualifier = tenant.Schema is { } schema ? $"{schema.Quoted}." : "public.";

            var rows = await CountAsync(
                tenant.Schema is null ? tenant.Pool : primary,
                $"SELECT (SELECT count(*) FROM {qualifier}order_notes WHERE id = $1 AND tenant_id = $3)"
                    + $" + (SELECT count(*) FROM {qualifier}customers WHERE id = $2)",
                cancellationToken,
                note,
                customer,
                tenant.Identifier.Value
            );

            Expect.That(rows == 2, $"The {tenant.Label} route holds {rows} of its 2 rows.");
        }

        var template = await CountAsync(
            primary,
            "SELECT (SELECT count(*) FROM public.order_notes WHERE id = $1)"
                + " + (SELECT count(*) FROM public.customers WHERE id = $2)",
            cancellationToken,
            note,
            customer
        );

        Expect.That(template == 0, $"The template's public schema holds {template} routed rows.");
    }

    private static async Task<long> CountAsync(
        NpgsqlDataSource dataSource,
        string sql,
        CancellationToken cancellationToken,
        params Guid[] values
    )
    {
        await using var command = dataSource.CreateCommand(sql);

        foreach (var value in values)
        {
            command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = value });
        }

        return (long)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    private static async Task VerifyUnknownTenantAsync(IHost host)
    {
        await using var scope = Authorized(host, TenantIdentifier.From(Guid.NewGuid()));

        try
        {
            _ = scope.ServiceProvider.GetRequiredService<ISession>();
        }
        catch (InvalidOperationException refusal)
            when (refusal.Message.Contains("No database route", StringComparison.Ordinal))
        {
            return;
        }

        throw new ExpectationFailedException("A tenant without a route received a session.");
    }

    private static async Task VerifyGlobalSessionAsync(
        IHost host,
        string primaryDatabase,
        CancellationToken cancellationToken
    )
    {
        var factory = host.Services.GetRequiredService<SessionFactory>();

        await using var global = factory.OpenSession(TenantScope.Global);

        var database = await global
            .CreateSQLQuery($"SELECT pg_catalog.current_database()::text")
            .UniqueResultAsync<string>(cancellationToken);

        Expect.That(database == primaryDatabase, $"The global session ran on database {database}.");
    }
}
