using System;
using Npgsql;
using Ordering.ContextSpike;
using Ordering.Persistence;
using Torpor.Npgsql;
using Torpor.Sessions;

var connectionString = Environment.GetEnvironmentVariable("TORPOR_TEST_PG");

if (string.IsNullOrWhiteSpace(connectionString))
{
    Console.Error.WriteLine("Set TORPOR_TEST_PG to a PostgreSQL connection string.");

    return 2;
}

await using var dataSource = new NpgsqlSlimDataSourceBuilder(connectionString)
    .EnableArrays()
    .Build();

await using (var command = dataSource.CreateCommand(OrderingSchema.ReadPostgreSql()))
{
    await command.ExecuteNonQueryAsync();
}

var factory = SessionFactory.Create(NpgsqlProvider.Create(dataSource), OrderingMappings.AddTo);

try
{
    await ContextWalkthrough.RunAsync(factory);
    Console.WriteLine("context spike: every expectation held.");

    return 0;
}
catch (InvalidOperationException failure)
    when (failure.Message.StartsWith("EXPECTED", StringComparison.Ordinal))
{
    Console.Error.WriteLine(failure.Message);

    return 1;
}
