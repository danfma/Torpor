using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Mapping;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql.Schema;
using Torpor.Sql.Syntax;
using Torpor.Testing.ManyToMany;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.SchemaCreation;

/// <summary>
/// The join tables of a creation script (ADR-0035, Slice 4; ADR-0040) against a real PostgreSQL: the
/// script runs on an empty database, validation then finds nothing, and the collections load through
/// the tables it made. A suite inherits them with <c>[InheritsTests]</c>, so they run under JIT and
/// Native AOT.
/// </summary>
public abstract class JoinTableSchemaScenarios(ScenarioDatabase database)
{
    [Test]
    public async Task ACompositeSharedKeyAndANativeEnumKeyValidateAndLoad()
    {
        await using var empty = await EmptyDatabase.CreateAsync(database);

        var factory = await CreatedAsync(empty, Composite);

        await factory.ValidateSchemaAsync();

        await empty.ExecuteAsync(
            """
            INSERT INTO m2m_shelves (branch, number) VALUES (1, 1);
            INSERT INTO m2m_books (branch, isbn, title) VALUES (1, 7, 'seven');
            INSERT INTO m2m_shelf_books (branch, shelf, isbn) VALUES (1, 1, 7);
            INSERT INTO m2m_routes (region, number) VALUES ('South', 4);
            INSERT INTO m2m_stops (zone, code, name) VALUES ('a', 2, 'pier');
            INSERT INTO m2m_route_stops (region, number, zone, code) VALUES ('South', 4, 'a', 2);
            """
        );

        await empty.DataSource.ReloadTypesAsync();

        await using var session = factory.OpenSession();

        var shelf = (
            await session.Get<M2mShelf, M2mShelfKey>(
                SessionApi.Async,
                new M2mShelfKey(1, 1),
                M2mShelfAssociations.Books
            )
        )!;

        var route = (
            await session.Get<M2mRoute, M2mRouteKey>(
                SessionApi.Async,
                new M2mRouteKey(M2mRegion.South, 4),
                M2mRouteAssociations.Stops
            )
        )!;

        await Assert.That(shelf.Books.Single().Title).IsEqualTo("seven");
        await Assert.That(route.Stops.Single().Name).IsEqualTo("pier");
    }

    [Test]
    public async Task ATenantOwnerOfGlobalAndOfTenantTargetsValidatesAndLoads()
    {
        await using var empty = await EmptyDatabase.CreateAsync(database);

        var factory = await CreatedAsync(empty, Tenants, TenantIsolation.Column);

        await factory.ValidateSchemaAsync();

        var (tenant, account, tag) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        await empty.ExecuteAsync(
            $"""
            INSERT INTO m2m_accounts (id, tenant_id) VALUES ('{account}', '{tenant}');
            INSERT INTO m2m_tags (id, title, rank) VALUES ('{tag}', 'global', 1);
            INSERT INTO m2m_account_tags (account_id, tag_id, tenant_id)
            VALUES ('{account}', '{tag}', '{tenant}');
            """
        );

        await using var session = factory.OpenSession(TenantIdentifier.From(tenant));

        var found = (
            await session.Get<M2mAccount, Guid>(
                SessionApi.Async,
                account,
                M2mAccountAssociations.Tags
            )
        )!;

        await Assert.That(found.Tags.Single().Title).IsEqualTo("global");

        await Assert
            .That(await empty.RowsAsync(KeysOf("m2m_project_members")))
            .IsEqualTo(
                Lines(
                    "m2m_project_members_pkey|PRIMARY KEY (tenant_id, project_id, member_id)",
                    "m2m_project_members_tenant_id_member_id_fkey|FOREIGN KEY (tenant_id, member_id) REFERENCES m2m_members(member_tenant, id)",
                    "m2m_project_members_tenant_id_project_id_fkey|FOREIGN KEY (tenant_id, project_id) REFERENCES m2m_projects(tenant_id, id)"
                )
            );
    }

    [Test]
    public async Task ASchemaASelfReferenceAndALongNameValidateAndLoad()
    {
        await using var empty = await EmptyDatabase.CreateAsync(database);

        var factory = await CreatedAsync(empty, Named, TenantIsolation.Column);

        await factory.ValidateSchemaAsync();

        var (playlist, song) = (Guid.NewGuid(), Guid.NewGuid());
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        var (tenant, cooperative, certification) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        await empty.ExecuteAsync(
            $"""
            INSERT INTO jts_playlists (id) VALUES ('{playlist}');
            INSERT INTO jts_songs (id) VALUES ('{song}');
            INSERT INTO jts_music.playlist_songs (playlist_id, song_id) VALUES ('{playlist}', '{song}');
            INSERT INTO jts_walkers (id) VALUES ('{first}'), ('{second}');
            INSERT INTO jts_follows (follower_id, followed_id) VALUES ('{first}', '{second}');
            INSERT INTO jts_cooperatives (id, cooperative_tenant) VALUES ('{cooperative}', '{tenant}');
            INSERT INTO jts_certifications (id, certification_tenant) VALUES ('{certification}', '{tenant}');
            INSERT INTO jts_regional_distribution_cooperative_certification_links
                (regional_cooperative_id, granted_certification_id, link_tenant)
            VALUES ('{cooperative}', '{certification}', '{tenant}');
            """
        );

        await using var session = factory.OpenSession(TenantIdentifier.From(tenant));

        var songs = (
            await session.Get<Playlist, Guid>(
                SessionApi.Async,
                playlist,
                PlaylistAssociations.Songs
            )
        )!;

        var walker = (
            await session.Get<Walker, Guid>(SessionApi.Async, first, WalkerAssociations.Follows)
        )!;

        var granted = (
            await session.Get<Cooperative, Guid>(
                SessionApi.Async,
                cooperative,
                CooperativeAssociations.Certifications
            )
        )!;

        await Assert.That(songs.Songs.Single().Id).IsEqualTo(song);
        await Assert.That(walker.Follows.Single().Id).IsEqualTo(second);
        await Assert.That(granted.Certifications.Single().Id).IsEqualTo(certification);

        await Assert
            .That(
                await empty.RowsAsync(
                    KeysOf("jts_regional_distribution_cooperative_certification_links")
                )
            )
            .IsEqualTo(
                Lines(
                    "jts_regional_distribution_cooperative_certificati_de1b78da_fkey|FOREIGN KEY (link_tenant, regional_cooperative_id) REFERENCES jts_cooperatives(cooperative_tenant, id)",
                    "jts_regional_distribution_cooperative_certificati_ff9ba52d_fkey|FOREIGN KEY (link_tenant, granted_certification_id) REFERENCES jts_certifications(certification_tenant, id)",
                    "jts_regional_distribution_cooperative_certification_links_pkey|PRIMARY KEY (link_tenant, regional_cooperative_id, granted_certification_id)"
                )
            );
    }

    // Validation does not compare indexes, so the second one is read from the catalog.
    [Test]
    public async Task TheSecondIndexOfAJoinTableIsOnTheTenantAndTheTargetKey()
    {
        await using var empty = await EmptyDatabase.CreateAsync(database);

        await CreatedAsync(empty, Tenants, TenantIsolation.Column);

        await Assert
            .That(
                await empty.RowsAsync(
                    """
                    SELECT indexdef FROM pg_indexes
                    WHERE tablename = 'm2m_project_members'
                    ORDER BY indexname COLLATE "C"
                    """
                )
            )
            .IsEqualTo(
                Lines(
                    "CREATE UNIQUE INDEX m2m_project_members_pkey ON public.m2m_project_members USING btree (tenant_id, project_id, member_id)",
                    "CREATE INDEX m2m_project_members_tenant_id_member_id_idx ON public.m2m_project_members USING btree (tenant_id, member_id)"
                )
            );
    }

    // The delete of a global target looks the join rows up by the target key alone.
    [Test]
    public async Task TheSecondIndexOfATenantJoinTableToAGlobalTargetIsOnTheTargetKey()
    {
        await using var empty = await EmptyDatabase.CreateAsync(database);

        var factory = await CreatedAsync(empty, Tenants, TenantIsolation.Column);

        await factory.ValidateSchemaAsync();

        await Assert
            .That(
                await empty.RowsAsync(
                    """
                    SELECT indexdef FROM pg_indexes
                    WHERE tablename = 'm2m_account_tags'
                    ORDER BY indexname COLLATE "C"
                    """
                )
            )
            .IsEqualTo(
                Lines(
                    "CREATE UNIQUE INDEX m2m_account_tags_pkey ON public.m2m_account_tags USING btree (tenant_id, account_id, tag_id)",
                    "CREATE INDEX m2m_account_tags_tag_id_idx ON public.m2m_account_tags USING btree (tag_id)"
                )
            );

        // Shows only that the lookup can use the index: the table is empty and sequential scans are off.
        // The pooled connection resets the setting when the command gives it back.
        var plan = await empty.RowsAsync(
            $"""
            SET enable_seqscan = off;
            EXPLAIN SELECT 1 FROM m2m_account_tags WHERE tag_id = '{Guid.NewGuid()}' FOR KEY SHARE;
            """
        );

        await Assert.That(plan).Contains("m2m_account_tags_tag_id_idx");
    }

    // Two factories, one database: each script makes its own join table of one name.
    [Test]
    public async Task TwoContextsWithOneJoinTableNameInTwoSchemasValidateAndLoad()
    {
        await using var empty = await EmptyDatabase.CreateAsync(database);

        var north = await CreatedAsync(empty, North);
        var south = await CreatedAsync(empty, South);

        await north.ValidateSchemaAsync();
        await south.ValidateSchemaAsync();

        var (catalog, item) = (Guid.NewGuid(), Guid.NewGuid());

        await empty.ExecuteAsync(
            $"""
            INSERT INTO jts_south.catalogs (id) VALUES ('{catalog}');
            INSERT INTO jts_south.items (id) VALUES ('{item}');
            INSERT INTO jts_south.catalog_items (catalog_id, item_id) VALUES ('{catalog}', '{item}');
            """
        );

        await using var session = south.OpenSession();

        var found = (
            await session.Get<SouthCatalog, Guid>(
                SessionApi.Async,
                catalog,
                SouthCatalogAssociations.Items
            )
        )!;

        await Assert.That(found.Items.Single().Id).IsEqualTo(item);
    }

    [Test]
    public async Task AHierarchyOwnerAndASubtypeTargetValidateWriteAndLoad()
    {
        await using var empty = await EmptyDatabase.CreateAsync(database);

        var factory = await CreatedAsync(empty, Hierarchy);

        await factory.ValidateSchemaAsync();

        var (laptop, kit, tag) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        await using (var writing = factory.OpenSession())
        {
            var added = new M2mTag(tag, "portable");
            var owner = new M2mLaptop(laptop);
            var linking = new M2mKit(kit);

            owner.Tags.Add(added);
            linking.Laptops.Add(owner);

            writing.Add(added);
            writing.Add(owner);
            writing.Add(linking);
            await writing.Flush(SessionApi.Async);
        }

        await using var reading = factory.OpenSession();

        var tagged = (
            await reading.Get<M2mAsset, Guid>(SessionApi.Async, laptop, M2mAssetAssociations.Tags)
        )!;

        var found = (
            await reading.Get<M2mKit, Guid>(SessionApi.Async, kit, M2mKitAssociations.Laptops)
        )!;

        await Assert.That(tagged.Tags.Single().Title).IsEqualTo("portable");
        await Assert.That(found.Laptops.Single().Id).IsEqualTo(laptop);
    }

    [Test]
    public async Task ValidationReportsAJoinTableThatIsMissingOrHasAnotherColumn()
    {
        await using var empty = await EmptyDatabase.CreateAsync(database);

        var factory = await CreatedAsync(empty, Composite);

        await empty.ExecuteAsync(
            """
            DROP TABLE m2m_route_stops;
            ALTER TABLE m2m_shelf_books DROP CONSTRAINT m2m_shelf_books_pkey;
            ALTER TABLE m2m_shelf_books DROP COLUMN shelf;
            ALTER TABLE m2m_shelf_books ALTER COLUMN isbn DROP NOT NULL;
            """
        );

        var failure = await Assert
            .That(async () => await factory.ValidateSchemaAsync())
            .Throws<SchemaValidationException>();

        await Assert
            .That(
                Lines(
                    failure!
                        .Mismatches.Select(mismatch =>
                            $"{mismatch.Kind} {mismatch.Table} {mismatch.Column}".TrimEnd()
                        )
                        .Order(StringComparer.Ordinal)
                )
            )
            .IsEqualTo(
                Lines(
                    "ColumnAllowsNull m2m_shelf_books isbn",
                    "MissingColumn m2m_shelf_books shelf",
                    "MissingTable m2m_route_stops"
                )
            );
    }

    private static async Task<SessionFactory> CreatedAsync(
        EmptyDatabase empty,
        Action<MappingCatalog> mappings,
        TenantIsolation? isolation = null
    )
    {
        var provider = NpgsqlProvider.Create(empty.DataSource);

        var factory = isolation is null
            ? SessionFactory.Create(provider, mappings)
            : SessionFactory.Create(provider, mappings, isolation);

        await empty.ExecuteAsync(factory.GenerateSchemaCreationScript().ToString());

        return factory;
    }

    private static string KeysOf(string table) => $"""
        SELECT conname::text, pg_get_constraintdef(oid)
        FROM pg_constraint
        WHERE contype IN ('p', 'f') AND conrelid = '{table}'::regclass
        ORDER BY conname::text COLLATE "C", pg_get_constraintdef(oid) COLLATE "C"
        """;

    private static string Lines(params System.Collections.Generic.IEnumerable<string> lines) =>
        string.Join('\n', lines);

    private static void Composite(MappingCatalog catalog)
    {
        catalog.Add<M2mRoutePersistence, M2mRoute, M2mRouteKey, M2mRouteSnapshot>();
        catalog.Add<M2mStopPersistence, M2mStop, M2mStopKey, M2mStopSnapshot>();
        catalog.Add<M2mShelfPersistence, M2mShelf, M2mShelfKey, M2mShelfSnapshot>();
        catalog.Add<M2mBookPersistence, M2mBook, M2mBookKey, M2mBookSnapshot>();

        var registry = new MappingCatalog();

        Torpor.Testing.ManyToMany.TorporMappings.AddTo(registry);

        foreach (
            var column in registry.EnumColumns.Where(column => column.Table.Name == "m2m_routes")
        )
        {
            catalog.AddEnumColumn(column);
        }
    }

    private static void Hierarchy(MappingCatalog catalog)
    {
        catalog.Add<M2mAssetPersistence, M2mAsset, Guid, M2mAssetSnapshot>();
        catalog.AddSubclass<M2mAsset, M2mLaptop>(DiscriminatorFilter.Of("laptop"));
        catalog.Add<M2mKitPersistence, M2mKit, Guid, M2mKitSnapshot>();
        catalog.Add<M2mTagPersistence, M2mTag, Guid, M2mTagSnapshot>();
        catalog.Add<M2mCoursePersistence, M2mCourse, Guid, M2mCourseSnapshot>();
    }

    private static void Tenants(MappingCatalog catalog)
    {
        catalog.Add<M2mCoursePersistence, M2mCourse, Guid, M2mCourseSnapshot>();
        catalog.Add<M2mTagPersistence, M2mTag, Guid, M2mTagSnapshot>();
        catalog.Add<M2mAccountPersistence, M2mAccount, Guid, M2mAccountSnapshot>();
        catalog.Add<M2mProjectPersistence, M2mProject, Guid, M2mProjectSnapshot>();
        catalog.Add<M2mMemberPersistence, M2mMember, Guid, M2mMemberSnapshot>();
    }

    private static void Named(MappingCatalog catalog)
    {
        catalog.Add<PlaylistPersistence, Playlist, Guid, PlaylistSnapshot>();
        catalog.Add<SongPersistence, Song, Guid, SongSnapshot>();
        catalog.Add<WalkerPersistence, Walker, Guid, WalkerSnapshot>();
        catalog.Add<CooperativePersistence, Cooperative, Guid, CooperativeSnapshot>();
        catalog.Add<CertificationPersistence, Certification, Guid, CertificationSnapshot>();
    }

    private static void North(MappingCatalog catalog)
    {
        catalog.Add<NorthCatalogPersistence, NorthCatalog, Guid, NorthCatalogSnapshot>();
        catalog.Add<NorthItemPersistence, NorthItem, Guid, NorthItemSnapshot>();
    }

    private static void South(MappingCatalog catalog)
    {
        catalog.Add<SouthCatalogPersistence, SouthCatalog, Guid, SouthCatalogSnapshot>();
        catalog.Add<SouthItemPersistence, SouthItem, Guid, SouthItemSnapshot>();
    }
}
