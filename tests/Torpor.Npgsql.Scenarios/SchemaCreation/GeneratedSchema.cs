using System;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Albums;
using Torpor.Npgsql.Scenarios.ElementCollections;
using Torpor.Sessions;
using Torpor.Sql.Enums;
using Torpor.Testing.Albums;
using Torpor.Testing.Publishing.Keys;

namespace Torpor.Npgsql.Scenarios.SchemaCreation;

/// <summary>
/// The tables of the reference, cascade, element collection and tenancy scenarios, made by the
/// creation script instead of their hand-written DDL (ADR-0040, test 6). It runs with plain
/// <c>CREATE TABLE</c> before that DDL, which then finds the tables there.
/// </summary>
public static class GeneratedSchema
{
    public static async Task CreateAsync(NpgsqlDataSource dataSource)
    {
        Action<MappingCatalog>[] catalogs =
        [
            Albums,
            ElementCollections,
            GeneratedElementCollectionCatalog.AddTo,
            Tenancy,
        ];

        foreach (var mappings in catalogs)
        {
            var script = SessionFactory
                .Create(NpgsqlProvider.Create(dataSource), mappings)
                .GenerateSchemaCreationScript();

            await using var command = dataSource.CreateCommand(script.ToString());

            await command.ExecuteNonQueryAsync();
        }
    }

    private static void Albums(MappingCatalog catalog)
    {
        catalog.Add<AlbumPersistence, Album, Guid, AlbumSnapshot>();
        catalog.Add<TrackPersistence, Track, Guid, TrackSnapshot>();
        catalog.Add<CreditPersistence, Credit, Guid, CreditSnapshot>();
        catalog.Add<ReviewPersistence, Review, Guid, ReviewSnapshot>();
        catalog.Add<GuestPersistence, Guest, Guid, GuestSnapshot>();
        catalog.Add<VoucherPersistence, Voucher, Guid, VoucherSnapshot>();
        catalog.Add<RedemptionPersistence, Redemption, Guid, RedemptionSnapshot>();
    }

    // The hand-built catalog registers no enum column for the region of its composite key, which a
    // generated registry does; without it the script would name a type it never creates.
    private static void ElementCollections(MappingCatalog catalog)
    {
        ElementCollectionCatalog.AddTo(catalog);
        catalog.AddEnumColumn(
            NativeEnumColumn.Of(
                schema: null,
                "ec_comp_tickets",
                "region",
                ElementCollectionCatalog.RegionType,
                "North",
                "South"
            )
        );
    }

    private static void Tenancy(MappingCatalog catalog)
    {
        catalog.Add<
            Scenarios.Tenancy.TenantFolderPersistence,
            Torpor.Testing.Publishing.Tenancy.TenantFolder,
            Guid,
            Scenarios.Tenancy.TenantFolderSnapshot
        >();
        catalog.Add<
            Scenarios.Tenancy.TenantDocumentPersistence,
            Torpor.Testing.Publishing.Tenancy.TenantDocument,
            Guid,
            Scenarios.Tenancy.TenantDocumentSnapshot
        >();
    }
}
