using System.Data;
using System.Threading.Tasks;
using Npgsql;

namespace Torpor.Benchmarks.Queries.ColumnMaps;

/// <summary>The two tables of the measurement, each with a hundred rows.</summary>
internal static class MeasuredDatabase
{
    public const int Rows = 100;

    private const string Schema = """
        DROP TABLE IF EXISTS cmc_narrow_items, cmc_wide_items;
        CREATE TABLE cmc_wide_items AS
        SELECT ('00000000-0000-0000-0000-' || lpad(i::text, 12, '0'))::uuid AS id,
               'name ' || i AS name, 'code-' || i AS code, 'a description of item ' || i AS description,
               'category ' || (i % 7) AS category, 'open' AS status,
               i AS quantity, i % 5 AS reserved_quantity, 10 AS reorder_level, 1 AS revision, i % 3 AS priority,
               (i * 1.25)::numeric AS unit_price, (i * 0.75)::numeric AS unit_cost, 0.05::numeric AS discount_rate,
               0.2::numeric AS tax_rate, 1.5::numeric AS weight,
               timestamptz '2026-01-01' AS created_at, timestamptz '2026-02-01' AS updated_at,
               timestamptz '2026-03-01' AS published_at, timestamptz '2027-01-01' AS expires_at,
               timestamptz '2026-04-01' AS reviewed_at,
               true AS is_active, true AS is_taxable, false AS is_archived, i % 2 = 0 AS is_featured
        FROM generate_series(1, 100) AS i;
        ALTER TABLE cmc_wide_items ADD PRIMARY KEY (id);
        CREATE TABLE cmc_narrow_items AS SELECT id, name, quantity, unit_price, created_at FROM cmc_wide_items;
        ALTER TABLE cmc_narrow_items ADD PRIMARY KEY (id);
        ANALYZE cmc_wide_items, cmc_narrow_items;
        """;

    public static async Task CreateAsync(string connectionString)
    {
        await using var source = NpgsqlDataSource.Create(connectionString);
        await using var command = source.CreateCommand(Schema);

        await command.ExecuteNonQueryAsync();
    }

    /// <summary>A reader with the header of a shape's results and no row, not positioned.</summary>
    public static async Task<NpgsqlDataReader> OpenHeaderAsync(
        NpgsqlDataSource source,
        MeasuredShape shape
    )
    {
        var command = source.CreateCommand($"SELECT {shape.SelectList} FROM {shape.Table} LIMIT 0");

        return await command.ExecuteReaderAsync(CommandBehavior.Default);
    }
}
