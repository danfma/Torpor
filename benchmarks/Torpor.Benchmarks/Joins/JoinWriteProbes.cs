using System;
using System.Threading.Tasks;
using Npgsql;

namespace Torpor.Benchmarks.Joins;

/// <summary>
/// Checks whether the one-statement writes work, and how they fail, for a native enum key and for a
/// data source without <c>EnableArrays</c>, prints it, and throws when a probe does not end as
/// expected. Nothing here is measured.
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

    private const string StoreBoth =
        "INSERT INTO join_bench_enum_links VALUES (1, 'red'), (1, 'green')";

    private enum Outcome
    {
        Works,
        DatatypeMismatch,
        ArraysNotSupported,
        Other,
    }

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

        await ReportAsync(
            arrays,
            new Probe("enum, text[] parameter", Insert, Outcome.DatatypeMismatch),
            Colors(typeName: null)
        );

        await ReportAsync(
            arrays,
            new Probe("enum, text[] parameter and a cast", CastInsert, Outcome.Works),
            Colors(typeName: null)
        );

        await ReportAsync(
            arrays,
            new Probe("enum, parameter named join_bench_color[], insert", Insert, Outcome.Works),
            Colors("join_bench_color[]")
        );

        await ReportAsync(
            arrays,
            new Probe(
                "enum, parameter named join_bench_color[], checked delete",
                CheckedDelete,
                Outcome.Works,
                Preparation: StoreBoth
            ),
            Colors("join_bench_color[]")
        );

        await ReportAsync(
            plain,
            new Probe("no EnableArrays, one statement", CastInsert, Outcome.ArraysNotSupported),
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

    /// <summary>Runs a probe, prints what happened and throws when it is not what was expected.</summary>
    private static async Task ReportAsync(
        NpgsqlDataSource source,
        Probe probe,
        NpgsqlParameter colors
    )
    {
        // Each probe starts from an empty table.
        await ExecuteAsync(source, "TRUNCATE join_bench_enum_links");

        if (probe.Preparation is not null)
        {
            await ExecuteAsync(source, probe.Preparation);
        }

        var (outcome, detail) = await AttemptAsync(source, probe.Sql, colors);

        Console.WriteLine($"// Probe: {probe.Name}: {detail}");

        if (outcome != probe.Expected)
        {
            throw new InvalidOperationException(
                $"Probe {probe.Name}: expected {probe.Expected}, got {outcome} ({detail})."
            );
        }
    }

    private static async Task<(Outcome Outcome, string Detail)> AttemptAsync(
        NpgsqlDataSource source,
        string sql,
        NpgsqlParameter colors
    )
    {
        try
        {
            await using var command = source.CreateCommand(sql);

            command.Parameters.Add(new NpgsqlParameter<long[]> { TypedValue = [1, 1] });
            command.Parameters.Add(colors);

            var rows = await command.ExecuteNonQueryAsync();

            // Every probe writes the two colors.
            return (rows == 2 ? Outcome.Works : Outcome.Other, $"works, {rows} rows");
        }
        catch (Exception failure) when (failure is NpgsqlException or InvalidCastException)
        {
            return (
                OutcomeOf(failure),
                $"fails, {failure.GetType().Name}: {failure.Message.ReplaceLineEndings(" ")}"
            );
        }
    }

    private static async Task ExecuteAsync(NpgsqlDataSource source, string sql)
    {
        await using var command = source.CreateCommand(sql);

        await command.ExecuteNonQueryAsync();
    }

    private static Outcome OutcomeOf(Exception failure) =>
        failure switch
        {
            PostgresException { SqlState: PostgresErrorCodes.DatatypeMismatch } =>
                Outcome.DatatypeMismatch,
            InvalidCastException => Outcome.ArraysNotSupported,
            _ => Outcome.Other,
        };

    private sealed record Probe(
        string Name,
        string Sql,
        Outcome Expected,
        string? Preparation = null
    );
}
