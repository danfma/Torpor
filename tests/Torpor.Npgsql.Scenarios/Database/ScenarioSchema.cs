using System.Threading.Tasks;
using Npgsql;

namespace Torpor.Npgsql.Scenarios.Database;

/// <summary>The tables of the scenario mappings, created if missing so a reused database keeps working.</summary>
internal static class ScenarioSchema
{
    private const string Ddl = """
        CREATE TABLE IF NOT EXISTS orders (
            id uuid PRIMARY KEY,
            number text NOT NULL,
            status text NOT NULL,
            notes text NULL,
            placed_at timestamp with time zone NULL,
            version integer NOT NULL,
            total_amount numeric NOT NULL,
            total_currency text NOT NULL
        );

        CREATE TABLE IF NOT EXISTS parcels (
            id uuid PRIMARY KEY,
            order_id uuid NULL
        );
        """;

    public static async Task CreateAsync(NpgsqlDataSource dataSource)
    {
        await using var command = dataSource.CreateCommand(Ddl);

        await command.ExecuteNonQueryAsync();
    }
}
