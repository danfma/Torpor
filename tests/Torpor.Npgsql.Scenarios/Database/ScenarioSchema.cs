using System.Threading.Tasks;
using Npgsql;
using Ordering.Persistence;

namespace Torpor.Npgsql.Scenarios.Database;

/// <summary>
/// The tables of the scenario mappings, created if missing so a reused database keeps working: the
/// Ordering schema plus the test-only <c>parcels</c> and <c>topics</c> tables. The key of
/// <c>topics</c> uses a nondeterministic ICU collation, so it compares case-insensitively.
/// </summary>
internal static class ScenarioSchema
{
    private const string ParcelsDdl = """
        CREATE TABLE IF NOT EXISTS parcels (
            id uuid PRIMARY KEY,
            order_id uuid NULL
        );
        """;

    private const string TopicsDdl = """
        CREATE COLLATION IF NOT EXISTS case_insensitive (
            provider = icu,
            locale = 'und-u-ks-level2',
            deterministic = false
        );

        CREATE TABLE IF NOT EXISTS topics (
            code text COLLATE case_insensitive PRIMARY KEY,
            title text NOT NULL
        );
        """;

    public static async Task CreateAsync(NpgsqlDataSource dataSource)
    {
        await using var command = dataSource.CreateCommand(
            OrderingSchema.ReadPostgreSql() + "\n" + ParcelsDdl + "\n" + TopicsDdl
        );

        await command.ExecuteNonQueryAsync();
    }
}
