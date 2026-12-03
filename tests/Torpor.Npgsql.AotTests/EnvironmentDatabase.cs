using System;
using System.Threading.Tasks;
using Torpor.Npgsql.Scenarios.Database;

namespace Torpor.Npgsql.AotTests;

/// <summary>
/// The PostgreSQL database named by the <c>TORPOR_TEST_PG</c> connection string. Testcontainers is
/// not used here: it is not Native AOT-safe, so CI provides a postgres service instead.
/// </summary>
public sealed class EnvironmentDatabase : ScenarioDatabase
{
    /// <summary>The environment variable holding the connection string.</summary>
    public const string Variable = "TORPOR_TEST_PG";

    /// <summary>Gets the connection string, or <see langword="null"/> when the variable is unset or blank.</summary>
    public static string? ConfiguredConnectionString =>
        Environment.GetEnvironmentVariable(Variable) is { } value
        && !string.IsNullOrWhiteSpace(value)
            ? value
            : null;

    protected override Task<string> StartAsync() =>
        Task.FromResult(
            ConfiguredConnectionString
                ?? throw new InvalidOperationException($"{Variable} is not set.")
        );
}
