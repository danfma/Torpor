using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Mapping;
using Torpor.Sessions;
using Torpor.Sql.Dialects;
using Torpor.Testing.Appointments;

namespace Torpor.Npgsql.Scenarios.Enums;

/// <summary>
/// The schema of the enum scenarios, built from the DDL the mappings expose (ADR-0021, Decision 9):
/// the native type and the check constraints are the text <c>EnumDdl</c> gives, applied as a
/// migration would apply them; only the tables are written by hand. It is built once per process,
/// before any data source of the scenarios opens, because Npgsql knows only the types that existed
/// when its data source first connected.
/// </summary>
internal static class EnumSchema
{
    public const string Name = "enum_scenarios";

    private static readonly SemaphoreSlim Gate = new(1, 1);

    private static bool _created;

    /// <summary>The DDL the appointment mappings expose, read from a catalog with no database.</summary>
    public static EnumDdlStatement[] Ddl()
    {
        var catalog = new MappingCatalog();

        AppointmentMappings.AddTo(catalog);

        return [.. catalog.EnumDdl(PostgreSqlDialect.Instance)];
    }

    public static async Task EnsureAsync(NpgsqlDataSource dataSource)
    {
        await Gate.WaitAsync();

        try
        {
            if (_created)
            {
                return;
            }

            await CreateAsync(dataSource);

            _created = true;
        }
        finally
        {
            Gate.Release();
        }
    }

    private static async Task CreateAsync(NpgsqlDataSource dataSource)
    {
        var ddl = Ddl();

        await Run(dataSource, $"DROP SCHEMA IF EXISTS {Name} CASCADE; CREATE SCHEMA {Name};");

        foreach (var type in ddl.Where(statement => statement.Kind == EnumDdlKind.CreateType))
        {
            await Run(dataSource, type.Sql);
        }

        // A label the C# enum does not declare, which the read must refuse.
        await Run(dataSource, $"ALTER TYPE {Name}.mood ADD VALUE 'Angry'");

        await Run(
            dataSource,
            $"""
            CREATE TABLE {Name}.appointments (
                id uuid PRIMARY KEY,
                status text NOT NULL,
                previous text NULL,
                kind smallint NOT NULL,
                access integer NOT NULL,
                mood {Name}.mood NOT NULL,
                backup {Name}.mood NULL
            );

            CREATE TABLE {Name}.legacy_appointments (
                id uuid PRIMARY KEY,
                status text NOT NULL,
                kind smallint NOT NULL,
                access integer NOT NULL,
                mood {Name}.mood NOT NULL
            );
            """
        );

        // The constraints of the constrained table only: the legacy table keeps accepting anything.
        foreach (
            var constraint in ddl.Where(statement =>
                statement.Kind == EnumDdlKind.AddCheckConstraint
                && statement.Table?.Name == "appointments"
            )
        )
        {
            await Run(dataSource, constraint.Sql);
        }
    }

    private static async Task Run(NpgsqlDataSource dataSource, string sql)
    {
        await using var command = dataSource.CreateCommand(sql);

        await command.ExecuteNonQueryAsync();
    }
}
