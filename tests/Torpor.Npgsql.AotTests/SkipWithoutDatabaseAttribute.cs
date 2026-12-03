using System;
using System.Threading.Tasks;

namespace Torpor.Npgsql.AotTests;

/// <summary>Skips the tests, saying why, when <c>TORPOR_TEST_PG</c> names no database.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class SkipWithoutDatabaseAttribute()
    : SkipAttribute(
        $"{EnvironmentDatabase.Variable} is not set: export a PostgreSQL connection string to run the Native AOT scenarios."
    )
{
    public override Task<bool> ShouldSkip(TestRegisteredContext context) =>
        Task.FromResult(EnvironmentDatabase.ConfiguredConnectionString is null);
}
