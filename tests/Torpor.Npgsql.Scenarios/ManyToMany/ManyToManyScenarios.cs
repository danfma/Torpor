using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.Diagnostics;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Testing.ManyToMany;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.ManyToMany;

/// <summary>
/// Live PostgreSQL scenarios for loading many-to-many collections (ADR-0035, Slice 2), mapped by
/// the source generator. A suite inherits them with <c>[InheritsTests]</c> and supplies the database.
/// </summary>
public abstract partial class ManyToManyScenarios(ScenarioDatabase database)
{
    private static readonly ConditionalWeakTable<ScenarioDatabase, SchemaGate> SchemaGates = new();

    private const string SchemaDdl = """
        DO $$
        BEGIN
            IF NOT EXISTS (SELECT 1 FROM pg_type WHERE typname = 'm2m_region') THEN
                CREATE TYPE m2m_region AS ENUM ('North', 'South');
            END IF;
        END $$;

        CREATE TABLE IF NOT EXISTS m2m_people (id uuid PRIMARY KEY, version integer NOT NULL);
        CREATE TABLE IF NOT EXISTS m2m_friendships (
            person_id uuid NOT NULL REFERENCES m2m_people (id),
            friend_id uuid NOT NULL REFERENCES m2m_people (id),
            PRIMARY KEY (person_id, friend_id)
        );
        CREATE TABLE IF NOT EXISTS m2m_assets (id uuid PRIMARY KEY, kind text NOT NULL);
        CREATE TABLE IF NOT EXISTS m2m_asset_tags (asset_id uuid NOT NULL, tag_id uuid NOT NULL);
        CREATE TABLE IF NOT EXISTS m2m_playlists (id uuid PRIMARY KEY, version integer NOT NULL);
        CREATE TABLE IF NOT EXISTS m2m_playlist_tags (playlist_id uuid NOT NULL, tag_id uuid NOT NULL);
        CREATE TABLE IF NOT EXISTS m2m_kits (id uuid PRIMARY KEY);
        CREATE TABLE IF NOT EXISTS m2m_kit_laptops (kit_id uuid NOT NULL, laptop_id uuid NOT NULL);
        CREATE TABLE IF NOT EXISTS m2m_courses (id uuid PRIMARY KEY, title text NOT NULL);
        CREATE TABLE IF NOT EXISTS m2m_tags (
            id uuid PRIMARY KEY,
            title text NOT NULL,
            rank integer NOT NULL
        );
        CREATE TABLE IF NOT EXISTS m2m_course_tags (
            id uuid NOT NULL REFERENCES m2m_courses (id),
            tag_id uuid NOT NULL REFERENCES m2m_tags (id),
            PRIMARY KEY (id, tag_id)
        );
        CREATE TABLE IF NOT EXISTS m2m_accounts (id uuid PRIMARY KEY, tenant_id uuid NOT NULL);
        CREATE TABLE IF NOT EXISTS m2m_account_tags (
            account_id uuid NOT NULL,
            tag_id uuid NOT NULL,
            tenant_id uuid NOT NULL,
            PRIMARY KEY (tenant_id, account_id, tag_id)
        );
        ALTER TABLE m2m_account_tags ENABLE ROW LEVEL SECURITY;
        DROP POLICY IF EXISTS by_tenant ON m2m_account_tags;
        CREATE POLICY by_tenant ON m2m_account_tags
            USING (tenant_id = current_setting('app.tenant', true)::uuid);
        CREATE TABLE IF NOT EXISTS m2m_projects (id uuid PRIMARY KEY, tenant_id uuid NOT NULL);
        CREATE TABLE IF NOT EXISTS m2m_members (
            id uuid PRIMARY KEY,
            member_tenant uuid NOT NULL,
            name text NOT NULL
        );
        CREATE TABLE IF NOT EXISTS m2m_project_members (
            project_id uuid NOT NULL,
            member_id uuid NOT NULL,
            tenant_id uuid NOT NULL,
            PRIMARY KEY (tenant_id, project_id, member_id)
        );
        CREATE TABLE IF NOT EXISTS m2m_clubs (id uuid PRIMARY KEY);
        CREATE TABLE IF NOT EXISTS m2m_badges (id uuid PRIMARY KEY, club_id uuid NOT NULL);
        CREATE TABLE IF NOT EXISTS m2m_club_tags (club_id uuid NOT NULL, tag_id uuid NOT NULL);
        CREATE TABLE IF NOT EXISTS m2m_club_courses (club_id uuid NOT NULL, course_id uuid NOT NULL);
        CREATE TABLE IF NOT EXISTS m2m_club_notes (club_id uuid NOT NULL, note text NOT NULL);
        CREATE TABLE IF NOT EXISTS m2m_routes (
            region m2m_region NOT NULL,
            number integer NOT NULL,
            PRIMARY KEY (region, number)
        );
        CREATE TABLE IF NOT EXISTS m2m_stops (
            zone text NOT NULL,
            code integer NOT NULL,
            name text NOT NULL,
            PRIMARY KEY (zone, code)
        );
        CREATE TABLE IF NOT EXISTS m2m_route_stops (
            region m2m_region NOT NULL,
            number integer NOT NULL,
            zone text NOT NULL,
            code integer NOT NULL,
            PRIMARY KEY (region, number, zone, code)
        );
        CREATE TABLE IF NOT EXISTS m2m_shelves (
            branch integer NOT NULL,
            number integer NOT NULL,
            PRIMARY KEY (branch, number)
        );
        CREATE TABLE IF NOT EXISTS m2m_books (
            branch integer NOT NULL,
            isbn integer NOT NULL,
            title text NOT NULL,
            PRIMARY KEY (branch, isbn)
        );
        CREATE TABLE IF NOT EXISTS m2m_shelf_books (
            branch integer NOT NULL,
            shelf integer NOT NULL,
            isbn integer NOT NULL,
            PRIMARY KEY (branch, shelf, isbn)
        );
        CREATE TABLE IF NOT EXISTS ja_boards (id uuid PRIMARY KEY);
        CREATE TABLE IF NOT EXISTS ja_numbers (id bigint PRIMARY KEY);
        CREATE TABLE IF NOT EXISTS ja_tickets (id uuid PRIMARY KEY);
        CREATE TABLE IF NOT EXISTS ja_words (id text PRIMARY KEY);
        CREATE TABLE IF NOT EXISTS ja_board_numbers (
            board_id uuid NOT NULL,
            number_id bigint NOT NULL,
            PRIMARY KEY (board_id, number_id)
        );
        CREATE TABLE IF NOT EXISTS ja_board_tickets (
            board_id uuid NOT NULL,
            ticket_id uuid NOT NULL,
            PRIMARY KEY (board_id, ticket_id)
        );
        CREATE TABLE IF NOT EXISTS ja_slots (id smallint PRIMARY KEY);
        CREATE TABLE IF NOT EXISTS ja_prices (id numeric PRIMARY KEY);
        CREATE TABLE IF NOT EXISTS ja_days (id date PRIMARY KEY);
        CREATE TABLE IF NOT EXISTS ja_seats (
            aisle boolean NOT NULL,
            number integer NOT NULL,
            PRIMARY KEY (aisle, number)
        );
        CREATE TABLE IF NOT EXISTS ja_board_slots (
            board_id uuid NOT NULL,
            slot_id smallint NOT NULL,
            PRIMARY KEY (board_id, slot_id)
        );
        CREATE TABLE IF NOT EXISTS ja_board_prices (
            board_id uuid NOT NULL,
            price_id numeric NOT NULL,
            PRIMARY KEY (board_id, price_id)
        );
        CREATE TABLE IF NOT EXISTS ja_board_days (
            board_id uuid NOT NULL,
            day_id date NOT NULL,
            PRIMARY KEY (board_id, day_id)
        );
        CREATE TABLE IF NOT EXISTS ja_board_seats (
            board_id uuid NOT NULL,
            aisle boolean NOT NULL,
            number integer NOT NULL,
            PRIMARY KEY (board_id, aisle, number)
        );
        CREATE TABLE IF NOT EXISTS ja_board_words (
            board_id uuid NOT NULL,
            word_id text NOT NULL,
            PRIMARY KEY (board_id, word_id)
        );
        """;

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task LoadsLazilyFromBothSidesAndLeavesTheSessionClean(SessionApi api)
    {
        await EnsureSchemaAsync();

        var (first, _, shared, _) = await SeedCoursesAsync();
        var log = new CommandLog();

        await using var source = ObservedDataSource.Open(database, "m2m-lazy", null, null, log);
        await using var session = CreateFactory(source.DataSource).OpenSession();

        var course = (await session.Get<M2mCourse, Guid>(api, first))!;

        await Assert.That(LazyCollections.IsInitialized(course.Tags)).IsFalse();

        await session.Initialize(api, course.Tags);

        await Assert.That(Titles(course.Tags)).IsEqualTo("only,shared");

        var tag = course.Tags.Single(t => t.Id == shared);

        await session.Initialize(api, tag.Courses);

        await Assert.That(tag.Courses.Count).IsEqualTo(2);
        await Assert.That(tag.Courses.Any(c => ReferenceEquals(c, course))).IsTrue();
        await Assert.That(session.IsDirty()).IsFalse();

        await session.Flush(api);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task BatchesTheOwnersInOneStatementAndSharesATarget(SessionApi api)
    {
        await EnsureSchemaAsync();

        var (first, second, shared, empty) = await SeedCoursesAsync();
        var log = new CommandLog();

        await using var source = ObservedDataSource.Open(database, "m2m-batch", null, null, log);
        await using var session = CreateFactory(source.DataSource).OpenSession();

        var one = (await session.Get<M2mCourse, Guid>(api, first))!;
        var two = (await session.Get<M2mCourse, Guid>(api, second))!;
        var none = (await session.Get<M2mCourse, Guid>(api, empty))!;
        var start = log.Statements.Length;

        await session.Initialize(api, one.Tags);

        await Assert.That(Statements(log, start)).IsEqualTo(1);
        await Assert.That(LazyCollections.IsInitialized(two.Tags)).IsTrue();
        await Assert.That(none.Tags.Count).IsEqualTo(0);

        await Assert
            .That(two.Tags.Single())
            .IsSameReferenceAs(one.Tags.Single(t => t.Id == shared));
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task FetchFillsEveryOwnerInOneMoreStatement(SessionApi api)
    {
        await EnsureSchemaAsync();

        var (first, second, shared, empty) = await SeedCoursesAsync();
        var log = new CommandLog();

        await using var source = ObservedDataSource.Open(database, "m2m-fetch", null, null, log);
        await using var session = CreateFactory(source.DataSource).OpenSession();

        var criteria = session.Query<M2mCourse>().Fetch(M2mCourseAssociations.Tags);
        var start = log.Statements.Length;
        var all = api == SessionApi.Sync ? criteria.List() : await criteria.ListAsync();

        await Assert.That(Statements(log, start)).IsEqualTo(2);

        var one = all.Single(c => c.Id == first);
        var two = all.Single(c => c.Id == second);

        await Assert.That(Titles(one.Tags)).IsEqualTo("only,shared");
        await Assert.That(Titles(two.Tags)).IsEqualTo("shared");
        await Assert.That(all.Single(c => c.Id == empty).Tags.Count).IsEqualTo(0);

        await Assert
            .That(two.Tags.Single())
            .IsSameReferenceAs(one.Tags.Single(t => t.Id == shared));
    }

    [Test]
    public async Task ADeletedTargetIsLeftOutOfALoadedCollection()
    {
        await EnsureSchemaAsync();

        await using var source = OpenSource();

        var (first, _, shared, _) = await SeedCoursesAsync();

        await using var session = CreateFactory(source.DataSource).OpenSession();

        session.Delete(session.Get<M2mTag, Guid>(shared)!);

        var course = session.Get<M2mCourse, Guid>(first)!;

        await Assert.That(Titles(course.Tags)).IsEqualTo("only");
    }

    [Test]
    public async Task AReadOnlyFetchTracksItsTargetsReadOnlyAndAWritableOneDoesNot()
    {
        await EnsureSchemaAsync();

        await using var source = OpenSource();

        var (first, _, _, _) = await SeedCoursesAsync();
        var factory = CreateFactory(source.DataSource);

        await using (var session = factory.OpenSession())
        {
            var course = session
                .Query<M2mCourse>()
                .SetReadOnly(true)
                .Fetch(M2mCourseAssociations.Tags)
                .List()
                .Single(c => c.Id == first);

            await Assert.That(session.IsReadOnly(course.Tags[0])).IsTrue();
        }

        await using (var session = factory.OpenSession())
        {
            session.DefaultReadOnly = true;

            var course = session
                .Query<M2mCourse>()
                .SetReadOnly(false)
                .Fetch(M2mCourseAssociations.Tags)
                .List()
                .Single(c => c.Id == first);

            await Assert.That(session.IsReadOnly(course.Tags[0])).IsFalse();
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AColumnBothKeysShareJoinsEachOwnerToItsOwnTargets(SessionApi api)
    {
        await EnsureSchemaAsync();

        var (north, south) = (
            Random.Shared.Next(1, 1_000_000),
            Random.Shared.Next(1_000_001, 2_000_000)
        );

        // The same shelf number and the same book number in two branches.
        await ExecuteAsync(
            $"""
            INSERT INTO m2m_shelves VALUES ({north}, 1), ({south}, 1);
            INSERT INTO m2m_books VALUES ({north}, 9, 'north'), ({south}, 9, 'south');
            INSERT INTO m2m_shelf_books VALUES ({north}, 1, 9), ({south}, 1, 9);
            """
        );

        await using var source = OpenSource();
        await using var session = CreateFactory(source.DataSource).OpenSession();

        var one = (await session.Get<M2mShelf, M2mShelfKey>(api, new M2mShelfKey(north, 1)))!;

        var two = (await session.Get<M2mShelf, M2mShelfKey>(api, new M2mShelfKey(south, 1)))!;

        await session.Initialize(api, one.Books);

        await Assert.That(one.Books.Single().Title).IsEqualTo("north");
        await Assert.That(two.Books.Single().Title).IsEqualTo("south");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GetWithTheAssociationLoadsTheCollection(SessionApi api)
    {
        await EnsureSchemaAsync();

        var (first, _, _, _) = await SeedCoursesAsync();

        await using var source = OpenSource();
        await using var session = CreateFactory(source.DataSource).OpenSession();

        var course = (await session.Get<M2mCourse, Guid>(api, first, M2mCourseAssociations.Tags))!;

        await Assert.That(LazyCollections.IsInitialized(course.Tags)).IsTrue();
        await Assert.That(Titles(course.Tags)).IsEqualTo("only,shared");
    }

    private static string Titles(IEnumerable<M2mTag> tags) =>
        string.Join(',', tags.Select(t => t.Title).Order(StringComparer.Ordinal));

    private static string Names(IEnumerable<M2mStop> stops) =>
        string.Join(',', stops.Select(s => s.Name).Order(StringComparer.Ordinal));

    private static int Statements(CommandLog log, int start) =>
        log.Statements[start..].Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;

    // A batch and a fetch bind the owners' keys as one array, which this data source does.
    private ObservedDataSource OpenSource() =>
        ObservedDataSource.Open(database, "m2m", null, null, new CommandLog());

    private static SessionFactory CreateFactory(NpgsqlDataSource dataSource) =>
        SessionFactory.Create(NpgsqlProvider.Create(dataSource), catalog =>
        {
            AddCourses(catalog);
            catalog.Add<M2mRoutePersistence, M2mRoute, M2mRouteKey, M2mRouteSnapshot>();
            catalog.Add<M2mStopPersistence, M2mStop, M2mStopKey, M2mStopSnapshot>();
            catalog.Add<M2mShelfPersistence, M2mShelf, M2mShelfKey, M2mShelfSnapshot>();
            catalog.Add<M2mBookPersistence, M2mBook, M2mBookKey, M2mBookSnapshot>();
        });

    private static SessionFactory CreateTenantFactory(NpgsqlDataSource dataSource) =>
        SessionFactory.Create(
            NpgsqlProvider.Create(dataSource),
            catalog =>
            {
                AddCourses(catalog);
                catalog.Add<M2mAccountPersistence, M2mAccount, Guid, M2mAccountSnapshot>();
                catalog.Add<M2mProjectPersistence, M2mProject, Guid, M2mProjectSnapshot>();
                catalog.Add<M2mMemberPersistence, M2mMember, Guid, M2mMemberSnapshot>();
            },
            TenantIsolation.Column
        );

    private static SessionFactory CreateClubFactory(NpgsqlDataSource dataSource) =>
        SessionFactory.Create(NpgsqlProvider.Create(dataSource), catalog =>
        {
            AddCourses(catalog);
            catalog.Add<M2mClubPersistence, M2mClub, Guid, M2mClubSnapshot>();
            catalog.Add<M2mBadgePersistence, M2mBadge, Guid, M2mBadgeSnapshot>();
        });

    private static void AddCourses(MappingCatalog catalog)
    {
        catalog.Add<M2mCoursePersistence, M2mCourse, Guid, M2mCourseSnapshot>();
        catalog.Add<M2mTagPersistence, M2mTag, Guid, M2mTagSnapshot>();
    }

    // Two courses share a tag, a third has none; the tables are shared by every test, so each
    // test reads only the rows it seeded.
    private async Task<(Guid First, Guid Second, Guid Shared, Guid Empty)> SeedCoursesAsync()
    {
        var (first, second, empty) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var (shared, only) = (Guid.NewGuid(), Guid.NewGuid());

        await ExecuteAsync(
            $"""
            INSERT INTO m2m_courses VALUES ('{first}', 'a'), ('{second}', 'b'), ('{empty}', 'c');
            INSERT INTO m2m_tags VALUES ('{shared}', 'shared', 7), ('{only}', 'only', 3);
            INSERT INTO m2m_course_tags VALUES
                ('{first}', '{shared}'), ('{first}', '{only}'), ('{second}', '{shared}');
            """
        );

        return (first, second, shared, empty);
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var command = database.DataSource.CreateCommand(sql);

        await command.ExecuteNonQueryAsync();
    }

    private async Task EnsureSchemaAsync()
    {
        var gate = SchemaGates.GetOrCreateValue(database);

        await gate.Lock.WaitAsync();

        try
        {
            if (!gate.Ready)
            {
                await ExecuteAsync(SchemaDdl);
                gate.Ready = true;
            }
        }
        finally
        {
            gate.Lock.Release();
        }
    }

    private sealed class SchemaGate
    {
        public SemaphoreSlim Lock { get; } = new(1, 1);

        public bool Ready { get; set; }
    }
}
