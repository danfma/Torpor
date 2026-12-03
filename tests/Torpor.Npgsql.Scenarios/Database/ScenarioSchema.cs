using System.Threading.Tasks;
using Npgsql;
using Ordering.Persistence;

namespace Torpor.Npgsql.Scenarios.Database;

/// <summary>
/// The tables of the scenario mappings, created if missing so a reused database keeps working: the
/// Ordering schema plus the test-only <c>parcels</c> table.
/// </summary>
internal static class ScenarioSchema
{
    private const string ParcelsDdl = """
        CREATE TABLE IF NOT EXISTS parcels (
            id uuid PRIMARY KEY,
            order_id uuid NULL
        );
        """;

    public static async Task CreateAsync(NpgsqlDataSource dataSource)
    {
        await using var command = dataSource.CreateCommand(
            OrderingSchema.ReadPostgreSql() + "\n" + ParcelsDdl
        );

        await command.ExecuteNonQueryAsync();
    }
}
