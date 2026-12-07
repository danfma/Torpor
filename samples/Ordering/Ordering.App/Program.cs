using System;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Ordering.App;
using Ordering.Persistence;
using Torpor.Hosting;
using Torpor.Npgsql;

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
    await using var dataSource = new NpgsqlSlimDataSourceBuilder(connectionString).Build();
    var builder = Host.CreateApplicationBuilder(args);

    builder.Services.AddSingleton(dataSource);
    builder.Services.AddTorpor(
        services => NpgsqlProvider.Create(services.GetRequiredService<NpgsqlDataSource>()),
        OrderingMappings.AddTo
    );
    builder.Services.AddSingleton<WalkthroughState>();
    builder.Services.AddSingleton<WalkthroughExitCode>();
    builder.Services.AddHostedService<OrderWalkthrough>();
    builder.Services.AddScoped<AddOrder>();
    builder.Services.AddScoped<LoadOrderTwice>();
    builder.Services.AddScoped<AnnotateOrder>();
    builder.Services.AddScoped<DeleteOrder>();
    builder.Services.AddScoped<RefuseAStaleUpdate>();
    builder.Services.AddScoped<RollBackOrder>();
    builder.Services.AddScoped<OrderForCustomers>();
    builder.Services.AddScoped<OrderWithLines>();

    using var host = builder.Build();
    var exitCode = host.Services.GetRequiredService<WalkthroughExitCode>();

    await using (var command = dataSource.CreateCommand(OrderingSchema.ReadPostgreSql()))
    {
        await command.ExecuteNonQueryAsync();
    }

    await host.RunAsync();

    return (int)exitCode.Value;
}
catch (ExpectationFailedException failure)
{
    Console.Error.WriteLine($"FAILED: {failure.Message}");

    return (int)ExitCode.ExpectationFailed;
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
