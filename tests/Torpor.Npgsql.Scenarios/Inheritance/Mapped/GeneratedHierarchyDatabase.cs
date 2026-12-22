using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sessions;
using Torpor.Sql.Dialects;
using Torpor.Sql.Enums;

namespace Torpor.Npgsql.Scenarios.Inheritance.Mapped;

/// <summary>The tables of the generated hierarchy scenarios, created once per database.</summary>
internal static class GeneratedHierarchyDatabase
{
    private const string Tables = """
        CREATE TABLE tph_gen.assets (
            id uuid PRIMARY KEY,
            version integer NOT NULL,
            asset_kind text NOT NULL,
            name text NOT NULL,
            cost numeric(18, 2) NOT NULL,
            serial text NULL,
            laptop_code text NULL,
            width integer NULL,
            height integer NULL,
            rating integer NULL,
            server_code text NULL,
            role text NULL,
            spec jsonb NULL,
            salvage numeric(18, 2) NULL,
            seats integer NULL
        );

        CREATE TABLE tph_gen.work_tickets (
            id uuid PRIMARY KEY,
            tenant_id uuid NOT NULL,
            kind tph_gen.ticket_kind NOT NULL,
            title text NOT NULL,
            level integer NULL
        );

        CREATE TABLE tph_gen.meters (id uuid PRIMARY KEY, kind integer NOT NULL, rate numeric(18, 2) NULL);
        CREATE TABLE tph_gen.entry_passes (id uuid PRIMARY KEY, kind character(1) NOT NULL, lounge text NULL);
        CREATE TABLE tph_gen.figures (id uuid PRIMARY KEY, shape integer NOT NULL, radius double precision NULL);
        CREATE TABLE tph_gen.workers (id uuid PRIMARY KEY, grade text NOT NULL, team text NULL);
        """;

    private static readonly ConditionalWeakTable<ScenarioDatabase, Gate> Gates = new();

    /// <summary>
    /// Opens a data source that knows the hierarchy tables' native type, which it learns when it
    /// first connects.
    /// </summary>
    public static async Task<NpgsqlDataSource> OpenAsync(ScenarioDatabase database)
    {
        var gate = Gates.GetOrCreateValue(database);

        await gate.Lock.WaitAsync();

        try
        {
            if (!gate.Created)
            {
                await CreateAsync(database.DataSource);
                gate.Created = true;
            }
        }
        finally
        {
            gate.Lock.Release();
        }

        return new NpgsqlSlimDataSourceBuilder(database.ConnectionString).Build();
    }

    // The native type and the check constraints are the text the generated enum registrations give,
    // applied as a migration would apply them; only the tables are written by hand.
    private static async Task CreateAsync(NpgsqlDataSource dataSource)
    {
        var catalog = new MappingCatalog();

        GeneratedHierarchyCatalog.AddTo(catalog);

        EnumDdlStatement[] enums =
        [
            .. EnumDdlScript.For(catalog.EnumColumns, PostgreSqlDialect.Instance),
        ];

        await ExecuteAsync(
            dataSource,
            "DROP SCHEMA IF EXISTS tph_gen CASCADE; CREATE SCHEMA tph_gen"
        );

        foreach (var type in enums.OfType<CreateEnumTypeDdl>())
        {
            await ExecuteAsync(dataSource, type.Sql);
        }

        await ExecuteAsync(dataSource, Tables);

        foreach (var constraint in enums.OfType<AddEnumConstraintDdl>())
        {
            await ExecuteAsync(dataSource, constraint.Sql);
        }
    }

    public static async Task ExecuteAsync(NpgsqlDataSource dataSource, string sql)
    {
        await using var command = dataSource.CreateCommand(sql);

        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Reads one row as text, <c>NULL</c> for a null column.</summary>
    public static async Task<string> RowAsync(NpgsqlDataSource dataSource, string sql, Guid id)
    {
        await using var command = dataSource.CreateCommand(sql);

        command.Parameters.AddWithValue(id);

        await using var reader = await command.ExecuteReaderAsync();

        if (!await reader.ReadAsync())
        {
            return "";
        }

        var values = new string[reader.FieldCount];

        for (var index = 0; index < values.Length; index++)
        {
            values[index] = await reader.IsDBNullAsync(index) ? "NULL" : reader.GetString(index);
        }

        return string.Join('|', values);
    }

    private sealed class Gate
    {
        public SemaphoreSlim Lock { get; } = new(1, 1);

        public bool Created { get; set; }
    }
}
