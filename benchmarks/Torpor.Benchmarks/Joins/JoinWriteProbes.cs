using System;
using System.Threading.Tasks;
using Npgsql;

namespace Torpor.Benchmarks.Joins;

/// <summary>
/// Prints whether the one-statement insert works, and how it fails, for a native enum key and for a
/// data source without <c>EnableArrays</c>. Nothing here is measured.
/// </summary>
internal static class JoinWriteProbes
{
    private const string Schema = """
        DROP TABLE IF EXISTS join_bench_enum_links;
        DROP TYPE IF EXISTS join_bench_color;
        CREATE TYPE join_bench_color AS ENUM ('red', 'green');
        CREATE TABLE join_bench_enum_links (
            owner_id bigint NOT NULL,
            color join_bench_color NOT NULL,
            PRIMARY KEY (owner_id, color)
        );
        """;

    private const string Insert =
        "INSERT INTO join_bench_enum_links (owner_id, color) SELECT * FROM unnest($1, $2)";

    private const string CastInsert =
        "INSERT INTO join_bench_enum_links (owner_id, color) "
        + "SELECT v.owner_id, v.color::join_bench_color FROM unnest($1, $2) AS v(owner_id, color)";

    private const string CheckedDelete =
        "DELETE FROM join_bench_enum_links AS j USING unnest($1, $2) WITH ORDINALITY AS v(owner_id, color, ord) "
        + "WHERE j.owner_id = v.owner_id AND j.color = v.color RETURNING v.ord";

    public static async Task RunAsync(string connectionString)
    {
        await using (var setup = NpgsqlDataSource.Create(connectionString))
        {
            await using var schema = setup.CreateCommand(Schema);

            await schema.ExecuteNonQueryAsync();
        }

        // Built after the type exists: Npgsql reads the types on its first connection.
        await using var arrays = new NpgsqlSlimDataSourceBuilder(connectionString)
            .EnableArrays()
            .Build();

        await using var plain = new NpgsqlSlimDataSourceBuilder(connectionString).Build();

        await ReportAsync(arrays, "enum, text[] parameter", Insert, Colors(typeName: null));

        await ReportAsync(
            arrays,
            "enum, text[] parameter and a cast",
            CastInsert,
            Colors(typeName: null)
        );

        await ReportAsync(
            arrays,
            "enum, parameter named join_bench_color[], insert",
            Insert,
            Colors("join_bench_color[]")
        );

        await ReportAsync(
            arrays,
            "enum, parameter named join_bench_color[], checked delete",
            CheckedDelete,
            Colors("join_bench_color[]")
        );

        await ReportAsync(
            plain,
            "no EnableArrays, one statement",
            CastInsert,
            Colors(typeName: null)
        );
    }

    private static NpgsqlParameter<string[]> Colors(string? typeName)
    {
        var colors = new NpgsqlParameter<string[]> { TypedValue = ["red", "green"] };

        if (typeName is not null)
        {
            colors.DataTypeName = typeName;
        }

        return colors;
    }

    private static async Task ReportAsync(
        NpgsqlDataSource source,
        string probe,
        string sql,
        NpgsqlParameter colors
    )
    {
        try
        {
            // Each probe starts from an empty table.
            await using (var empty = source.CreateCommand("TRUNCATE join_bench_enum_links"))
            {
                await empty.ExecuteNonQueryAsync();
            }

            if (sql == CheckedDelete)
            {
                await using var store = source.CreateCommand(
                    "INSERT INTO join_bench_enum_links VALUES (1, 'red'), (1, 'green')"
                );

                await store.ExecuteNonQueryAsync();
            }

            await using var command = source.CreateCommand(sql);

            command.Parameters.Add(new NpgsqlParameter<long[]> { TypedValue = [1, 1] });
            command.Parameters.Add(colors);

            var rows = await command.ExecuteNonQueryAsync();

            Console.WriteLine($"// Probe: {probe}: works, {rows} rows");
        }
        catch (Exception failure) when (failure is NpgsqlException or InvalidCastException)
        {
            Console.WriteLine(
                $"// Probe: {probe}: fails, {failure.GetType().Name}: {failure.Message.ReplaceLineEndings(" ")}"
            );
        }
    }
}
