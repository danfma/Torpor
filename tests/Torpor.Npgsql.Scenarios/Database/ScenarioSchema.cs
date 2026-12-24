using System.Threading.Tasks;
using Npgsql;
using Ordering.Persistence;

namespace Torpor.Npgsql.Scenarios.Database;

/// <summary>
/// The tables of the scenario mappings, created if missing so a reused database keeps working: the
/// Ordering schema plus the test-only <c>parcels</c>, <c>topics</c> and album tables (real foreign keys, ADR-0009). The key of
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

    private const string AlbumsDdl = """
        CREATE TABLE IF NOT EXISTS albums (
            id uuid PRIMARY KEY,
            title text NOT NULL
        );

        CREATE TABLE IF NOT EXISTS tracks (
            id uuid PRIMARY KEY,
            title text NOT NULL,
            album_id uuid NOT NULL REFERENCES albums (id)
        );

        CREATE TABLE IF NOT EXISTS credits (
            id uuid PRIMARY KEY,
            name text NOT NULL,
            track_id uuid NOT NULL REFERENCES tracks (id)
        );

        CREATE TABLE IF NOT EXISTS reviews (
            id uuid PRIMARY KEY,
            text text NOT NULL,
            album_id uuid NOT NULL REFERENCES albums (id)
        );

        CREATE TABLE IF NOT EXISTS guests (
            id uuid PRIMARY KEY,
            name text NOT NULL,
            album_id uuid NOT NULL REFERENCES albums (id)
        );

        CREATE TABLE IF NOT EXISTS vouchers (
            id uuid PRIMARY KEY,
            code text NOT NULL
        );

        CREATE TABLE IF NOT EXISTS redemptions (
            id uuid PRIMARY KEY,
            voucher_id uuid REFERENCES vouchers (id)
        );
        """;

    public static async Task CreateAsync(NpgsqlDataSource dataSource)
    {
        await using var command = dataSource.CreateCommand(
            OrderingSchema.ReadPostgreSql()
                + "\n"
                + ParcelsDdl
                + "\n"
                + TopicsDdl
                + "\n"
                + AlbumsDdl
                + "\n"
                + Tenancy.TenantScenarios.Ddl
                + "\n"
                + Modules.SchemaScenarios.Ddl
                + "\n"
                + RowSecurity.RowSecurityScenarios.Ddl
                + "\n"
                + Trees.SelfReferenceScenarios.Ddl
                + "\n"
                + Contexts.TextQueryScenarios.Ddl
                + "\n"
                + Contexts.FunctionQueryScenarios.Ddl
                + "\n"
                + RowVersions.RowVersionScenarios.Ddl
                + "\n"
                + RowVersions.ConvertedVersionScenarios.Ddl
                + "\n"
                + OwnedCollections.OwnedCollectionScenarios.Ddl
                + "\n"
                + CompositeKeys.CompositeKeyScenarios.Ddl
                + "\n"
                + Locking.PessimisticLockScenarios.Ddl
                + "\n"
                + OwnerGuards.OwnerGuardScenarios.Ddl
                + "\n"
                + SqlQueries.SqlQueryScenarios.Ddl
                + "\n"
                + Documents.DocumentScenarios.Ddl
                + "\n"
                + ReadOnly.ImmutableEntityScenarios.Ddl
                + "\n"
                + SchemaValidation.SchemaValidationScenarios.RegistryDdl
                + "\n"
                + ProjectedReads.CriteriaProjectionScenarios.Ddl
                + "\n"
                + NativeSql.SqlFragmentScenarios.Ddl
        );

        await command.ExecuteNonQueryAsync();
    }
}
