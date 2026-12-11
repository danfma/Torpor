using System;
using System.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Ordering.App;
using Ordering.Domain.Orders;
using Ordering.Persistence;
using Torpor.Hosting;
using Torpor.Npgsql;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;

const string Primary = "TORPOR_ORDERING_PG";
const string Fallback = "TORPOR_TEST_PG";

var connectionString = Read(Primary) ?? Read(Fallback);

if (connectionString is null)
{
    Console.Error.WriteLine($"Set {Primary} (or {Fallback}) to a PostgreSQL connection string.");

    return (int)ExitCode.MissingConnectionString;
}

try
{
    // The slim builder keeps Npgsql trimming and Native AOT friendly.
    await using var dataSource = new NpgsqlSlimDataSourceBuilder(connectionString)
        .EnableArrays()
        .Build();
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

    builder.Services.AddOrderingWalkthrough();

    var host = builder.Build();
    await using var hostDisposal = (IAsyncDisposable)host;
    var exitCode = host.Services.GetRequiredService<WalkthroughExitCode>();

    await using (var command = dataSource.CreateCommand(OrderingSchema.ReadPostgreSql()))
    {
        await command.ExecuteNonQueryAsync();
    }

    await host.RunAsync();

    if (exitCode.Value != ExitCode.Success)
    {
        return (int)exitCode.Value;
    }

    // A second host over the same mappings: a database and a schema per tenant.
    // Ctrl+C cancels it as it stops the first host.
    using var interrupted = new CancellationTokenSource();

    ConsoleCancelEventHandler interrupt = (_, pressed) =>
    {
        pressed.Cancel = true;
        interrupted.Cancel();
    };

    Console.CancelKeyPress += interrupt;

    try
    {
        await TenantRoutingWalkthrough.RunAsync(connectionString, dataSource, interrupted.Token);
    }
    finally
    {
        Console.CancelKeyPress -= interrupt;
    }

    return (int)ExitCode.Success;
}
catch (ExpectationFailedException failure)
{
    Console.Error.WriteLine($"FAILED: {failure.Message}");

    return (int)ExitCode.ExpectationFailed;
}
catch (OperationCanceledException)
{
    return (int)ExitCode.Success;
}
catch (Exception error)
{
    Console.Error.WriteLine($"UNEXPECTED: {error}");

    return (int)ExitCode.Unexpected;
}

// Returns the variable's value, or null when it is unset, empty or whitespace.
static string? Read(string name) =>
    Environment.GetEnvironmentVariable(name) is { } value && !string.IsNullOrWhiteSpace(value)
        ? value
        : null;
