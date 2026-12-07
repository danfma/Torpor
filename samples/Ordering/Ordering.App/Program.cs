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
    builder.Services.AddTorpor(NpgsqlProvider.Create(dataSource), OrderingMappings.AddTo);
    builder.Services.AddScoped<OrderWalkthrough>();

    using var host = builder.Build();

    await using (var command = dataSource.CreateCommand(OrderingSchema.ReadPostgreSql()))
    {
        await command.ExecuteNonQueryAsync();
    }

    await using var scope = host.Services.CreateAsyncScope();
    var walkthrough = scope.ServiceProvider.GetRequiredService<OrderWalkthrough>();

    await walkthrough.RunAsync();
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

Console.WriteLine("Ordering walkthrough completed.");

return (int)ExitCode.Success;

// Returns the variable's value, or null when it is unset, empty or whitespace.
static string? Read(string name) =>
    Environment.GetEnvironmentVariable(name) is { } value && !string.IsNullOrWhiteSpace(value)
        ? value
        : null;
