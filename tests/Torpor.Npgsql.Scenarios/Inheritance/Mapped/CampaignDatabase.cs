using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;

namespace Torpor.Npgsql.Scenarios.Inheritance.Mapped;

/// <summary>The tables of the campaign scenarios, created once per database.</summary>
internal static class CampaignDatabase
{
    private const string Tables = """
        DROP SCHEMA IF EXISTS tph_gen_assoc CASCADE;
        CREATE SCHEMA tph_gen_assoc;

        CREATE TABLE tph_gen_assoc.planners (id uuid PRIMARY KEY, tenant_id uuid NOT NULL, name text NOT NULL);

        CREATE TABLE tph_gen_assoc.campaigns (
            region text NOT NULL,
            number uuid NOT NULL,
            tenant_id uuid NOT NULL,
            kind text NOT NULL,
            sender_id uuid NULL,
            planner_id uuid NULL,
            reviewer_id uuid NULL,
            archive_id uuid NULL,
            folder_id uuid NULL,
            PRIMARY KEY (region, number)
        );

        CREATE TABLE tph_gen_assoc.folders (id uuid PRIMARY KEY, tenant_id uuid NOT NULL, name text NOT NULL);

        CREATE TABLE tph_gen_assoc.reminders (
            id uuid PRIMARY KEY,
            tenant_id uuid NOT NULL,
            campaign_region text NOT NULL,
            campaign_number uuid NOT NULL
        );

        CREATE TABLE tph_gen_assoc.campaign_notes (
            id uuid PRIMARY KEY,
            tenant_id uuid NOT NULL,
            text text NOT NULL,
            campaign_region text NOT NULL,
            campaign_number uuid NOT NULL
        );

        CREATE TABLE tph_gen_assoc.email_recipients (
            id uuid PRIMARY KEY,
            tenant_id uuid NOT NULL,
            address text NOT NULL,
            campaign_region text NOT NULL,
            campaign_number uuid NOT NULL
        );

        CREATE TABLE tph_gen_assoc.sms_recipients (
            id uuid PRIMARY KEY,
            tenant_id uuid NOT NULL,
            number text NOT NULL,
            campaign_region text NOT NULL,
            campaign_number uuid NOT NULL
        );

        CREATE TABLE tph_gen_assoc.attachments (
            id uuid PRIMARY KEY,
            tenant_id uuid NOT NULL,
            name text NOT NULL,
            campaign_region text NULL,
            campaign_number uuid NULL
        );

        CREATE TABLE tph_gen_assoc.email_tags (
            campaign_region text NOT NULL,
            campaign_number uuid NOT NULL,
            tenant_id uuid NOT NULL,
            tag text NOT NULL
        );

        CREATE TABLE tph_gen_assoc.sms_tags (
            campaign_region text NOT NULL,
            campaign_number uuid NOT NULL,
            tenant_id uuid NOT NULL,
            tag text NOT NULL
        );
        """;

    private static readonly ConditionalWeakTable<ScenarioDatabase, Gate> Gates = new();

    public static async Task<NpgsqlDataSource> OpenAsync(ScenarioDatabase database)
    {
        var gate = Gates.GetOrCreateValue(database);

        await gate.Lock.WaitAsync();

        try
        {
            if (!gate.Created)
            {
                await using var command = database.DataSource.CreateCommand(Tables);

                await command.ExecuteNonQueryAsync();
                gate.Created = true;
            }
        }
        finally
        {
            gate.Lock.Release();
        }

        return new NpgsqlSlimDataSourceBuilder(database.ConnectionString).Build();
    }

    public static async Task<long> CountAsync(
        NpgsqlDataSource dataSource,
        string table,
        Guid tenant
    )
    {
        await using var command = dataSource.CreateCommand(
            $"SELECT count(*) FROM tph_gen_assoc.{table} WHERE tenant_id = $1"
        );

        command.Parameters.AddWithValue(tenant);

        return (long)(await command.ExecuteScalarAsync())!;
    }

    private sealed class Gate
    {
        public SemaphoreSlim Lock { get; } = new(1, 1);

        public bool Created { get; set; }
    }
}
