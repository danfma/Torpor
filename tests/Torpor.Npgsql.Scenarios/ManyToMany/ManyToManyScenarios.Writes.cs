using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Testing.ManyToMany;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.ManyToMany;

/// <summary>Live PostgreSQL scenarios for writing join tables (ADR-0035, Slice 3).</summary>
public abstract partial class ManyToManyScenarios
{
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFlushWritesOnlyTheLinksThatChanged(SessionApi api)
    {
        await EnsureSchemaAsync();

        var (first, _, shared, _) = await SeedCoursesAsync();
        var added = Guid.CreateVersion7();

        await ExecuteAsync($"INSERT INTO m2m_tags VALUES ('{added}', 'added', 0)");

        await using var source = OpenSource();
        await using var session = CreateFactory(source.DataSource).OpenSession();

        var course = (await session.Get<M2mCourse, Guid>(api, first))!;
        var tag = (await session.Get<M2mTag, Guid>(api, added))!;

        await session.Initialize(api, course.Tags);

        course.Tags.Remove(course.Tags.Single(t => t.Id == shared));
        course.Tags.Add(tag);

        await session.Flush(api);

        await Assert.That(await TagsOfCourseAsync(first)).IsEqualTo("added,only");
        await Assert.That(session.IsDirty()).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUnloadedCollectionTakesALinkWithoutLoading(SessionApi api)
    {
        await EnsureSchemaAsync();

        var (_, _, shared, empty) = await SeedCoursesAsync();

        await using var source = OpenSource();
        await using var session = CreateFactory(source.DataSource).OpenSession();

        var course = (await session.Get<M2mCourse, Guid>(api, empty))!;
        var tag = (await session.Get<M2mTag, Guid>(api, shared))!;

        course.Tags.Add(tag);

        await session.Flush(api);

        await Assert.That(LazyCollections.IsInitialized(course.Tags)).IsFalse();
        await Assert.That(await TagsOfCourseAsync(empty)).IsEqualTo("shared");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CompositeAndSharedKeysAreWrittenAndUnlinked(SessionApi api)
    {
        await EnsureSchemaAsync();

        var (branch, number) = (Random.Shared.Next(2_000_000, 3_000_000), 1);

        await ExecuteAsync(
            $"""
            INSERT INTO m2m_shelves VALUES ({branch}, {number});
            INSERT INTO m2m_books VALUES ({branch}, 9, 'nine'), ({branch}, 10, 'ten');
            INSERT INTO m2m_shelf_books VALUES ({branch}, {number}, 9);
            """
        );

        await using var source = OpenSource();
        await using var session = CreateFactory(source.DataSource).OpenSession();

        var shelf = (
            await session.Get<M2mShelf, M2mShelfKey>(api, new M2mShelfKey(branch, number))
        )!;

        var ten = (await session.Get<M2mBook, M2mBookKey>(api, new M2mBookKey(branch, 10)))!;

        await session.Initialize(api, shelf.Books);

        shelf.Books.Clear();
        shelf.Books.Add(ten);

        await session.Flush(api);

        await Assert
            .That(
                await ScalarAsync(
                    $"SELECT string_agg(isbn::text, ',' ORDER BY isbn) FROM m2m_shelf_books WHERE branch = {branch}"
                )
            )
            .IsEqualTo("10");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingAnOwnerRemovesItsLinksFirst(SessionApi api)
    {
        await EnsureSchemaAsync();

        var (first, _, _, _) = await SeedCoursesAsync();

        await using var source = OpenSource();
        await using var session = CreateFactory(source.DataSource).OpenSession();

        session.Delete((await session.Get<M2mCourse, Guid>(api, first))!);

        await session.Flush(api);

        await Assert
            .That(await ScalarAsync($"SELECT count(*) FROM m2m_course_tags WHERE id = '{first}'"))
            .IsEqualTo("0");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task PeopleWhoLinkEachOtherAreAddedAndRemovedInOneFlush(SessionApi api)
    {
        await EnsureSchemaAsync();

        await using var source = OpenSource();
        var factory = CreateWriteFactory(source.DataSource);
        var (ann, bob) = (new M2mPerson(Guid.CreateVersion7()), Guid.CreateVersion7());

        await using (var session = factory.OpenSession())
        {
            var other = new M2mPerson(bob);

            session.Add(ann);
            session.Add(other);
            ann.Friends.Add(other);
            other.Friends.Add(ann);
            ann.Friends.Add(ann);

            await session.Flush(api);
        }

        await Assert.That(await FriendsOfAsync(ann.Id)).IsEqualTo(2);

        await using (var session = factory.OpenSession())
        {
            var first = (await session.Get<M2mPerson, Guid>(api, ann.Id))!;
            var second = (await session.Get<M2mPerson, Guid>(api, bob))!;

            await session.Initialize(api, second.Friends);

            // The link to the deleted person goes before the row it names.
            second.Friends.Clear();
            session.Delete(first);

            await session.Flush(api);
        }

        await Assert.That(await FriendsOfAsync(bob)).IsEqualTo(0);
    }

    [Test]
    public async Task ConcurrentChangesOfAVersionedOwnerConflictInsteadOfDeadlocking()
    {
        await EnsureSchemaAsync();

        await using var source = OpenSource();
        var factory = CreateWriteFactory(source.DataSource);
        var ids = await SeedPeopleAsync(3);

        await using var first = factory.OpenSession();
        await using var second = factory.OpenSession();

        using var winner = first.BeginTransaction();
        using var loser = second.BeginTransaction();

        var mine = (await first.GetAsync<M2mPerson, Guid>(ids[0]))!;
        var theirs = (await second.GetAsync<M2mPerson, Guid>(ids[0]))!;

        mine.Friends.Add((await first.GetAsync<M2mPerson, Guid>(ids[1]))!);
        theirs.Friends.Add((await second.GetAsync<M2mPerson, Guid>(ids[2]))!);

        await first.FlushAsync();

        var blocked = Task.Run(() => second.FlushAsync().AsTask());

        await winner.CommitAsync();

        await Assert.That(async () => await blocked).Throws<StaleObjectStateException>();
        await Assert.That(await FriendsOfAsync(ids[0])).IsEqualTo(1);
    }

    // The owner guard goes before the bulk delete, so a stale replacement removes no link.
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AStaleReplacementOfAVersionedOwnerKeepsEveryLink(SessionApi api)
    {
        await EnsureSchemaAsync();

        var ids = await SeedPeopleAsync(3);

        await using var source = OpenSource();
        var factory = CreateWriteFactory(source.DataSource);

        await using var one = factory.OpenSession();
        await using var two = factory.OpenSession();

        var mine = (await one.Get<M2mPerson, Guid>(api, ids[0]))!;
        var theirs = (await two.Get<M2mPerson, Guid>(api, ids[0]))!;

        mine.Friends.Add((await one.Get<M2mPerson, Guid>(api, ids[1]))!);

        await one.Flush(api);

        theirs.Replace([(await two.Get<M2mPerson, Guid>(api, ids[2]))!]);

        await Assert.That(async () => await two.Flush(api)).Throws<StaleObjectStateException>();
        await Assert.That(await FriendsOfAsync(ids[0])).IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUnlinkAnotherSessionDidFirstIsStale(SessionApi api)
    {
        await EnsureSchemaAsync();

        var (first, _, _, _) = await SeedCoursesAsync();

        await using var source = OpenSource();
        var factory = CreateFactory(source.DataSource);

        await using var one = factory.OpenSession();
        await using var two = factory.OpenSession();

        var mine = (await one.Get<M2mCourse, Guid>(api, first))!;
        var theirs = (await two.Get<M2mCourse, Guid>(api, first))!;

        await one.Initialize(api, mine.Tags);
        await two.Initialize(api, theirs.Tags);

        mine.Tags.Clear();
        theirs.Tags.Clear();

        await one.Flush(api);

        var failure = await Assert
            .That(async () => await two.Flush(api))
            .Throws<StaleObjectStateException>();

        await Assert.That(failure!.EntityType).IsEqualTo(typeof(M2mCourse));
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailedLinkRollsBackEveryWriteOfTheFlush(SessionApi api)
    {
        await EnsureSchemaAsync();

        var (_, _, shared, empty) = await SeedCoursesAsync();
        var ids = await SeedPeopleAsync(2);

        await using var source = OpenSource();
        await using var session = CreateWriteFactory(source.DataSource).OpenSession();

        var person = (await session.Get<M2mPerson, Guid>(api, ids[0]))!;

        person.Friends.Add((await session.Get<M2mPerson, Guid>(api, ids[1]))!);
        person.Friends.Add(new M2mPerson(Guid.CreateVersion7()));

        await Assert.That(async () => await session.Flush(api)).ThrowsException();
        await Assert.That(await FriendsOfAsync(ids[0])).IsEqualTo(0);

        await Assert
            .That(await ScalarAsync($"SELECT version FROM m2m_people WHERE id = '{ids[0]}'"))
            .IsEqualTo("1");
    }

    [Test]
    [Arguments(SessionApi.Sync, false)]
    [Arguments(SessionApi.Async, true)]
    public async Task AnEvictedOrClearedOwnerWritesNoLink(SessionApi api, bool loaded)
    {
        await EnsureSchemaAsync();

        var (_, _, shared, empty) = await SeedCoursesAsync();

        await using var source = OpenSource();
        await using var session = CreateFactory(source.DataSource).OpenSession();

        var evicted = (await session.Get<M2mCourse, Guid>(api, empty))!;
        var tag = (await session.Get<M2mTag, Guid>(api, shared))!;

        if (loaded)
        {
            await session.Initialize(api, evicted.Tags);
        }

        evicted.Tags.Add(tag);
        session.Evict(evicted);

        await session.Flush(api);

        var cleared = (await session.Get<M2mCourse, Guid>(api, empty))!;

        cleared.Tags.Add(tag);
        session.Clear();

        await session.Flush(api);

        await Assert.That(await TagsOfCourseAsync(empty)).IsNull();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnEvictedTargetKeepsItsLinkWhenItHasARow(SessionApi api)
    {
        await EnsureSchemaAsync();

        var (_, _, shared, empty) = await SeedCoursesAsync();

        await using var source = OpenSource();
        await using var session = CreateFactory(source.DataSource).OpenSession();

        var course = (await session.Get<M2mCourse, Guid>(api, empty))!;
        var tag = (await session.Get<M2mTag, Guid>(api, shared))!;

        course.Tags.Add(tag);
        session.Evict(tag);

        await session.Flush(api);

        await Assert.That(await TagsOfCourseAsync(empty)).IsEqualTo("shared");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnEvictedNewTargetTakesItsLinkWithIt(SessionApi api)
    {
        await EnsureSchemaAsync();

        var ids = await SeedPeopleAsync(1);

        await using var source = OpenSource();
        await using var session = CreateWriteFactory(source.DataSource).OpenSession();

        var person = (await session.Get<M2mPerson, Guid>(api, ids[0]))!;
        var added = new M2mPerson(Guid.CreateVersion7());

        person.Friends.Add(added);
        session.Add(added);
        session.Evict(added);

        await session.Flush(api);

        await Assert.That(await FriendsOfAsync(ids[0])).IsEqualTo(0);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task APromotionWritesNeitherWhatChangedWhileReadOnlyNorItsUndoing(SessionApi api)
    {
        await EnsureSchemaAsync();

        var (first, _, shared, _) = await SeedCoursesAsync();
        var added = Guid.CreateVersion7();

        await ExecuteAsync($"INSERT INTO m2m_tags VALUES ('{added}', 'added', 0)");

        await using var source = OpenSource();
        await using var session = CreateFactory(source.DataSource).OpenSession();

        var course = (await session.Get<M2mCourse, Guid>(api, first))!;
        var tag = (await session.Get<M2mTag, Guid>(api, added))!;

        await session.Initialize(api, course.Tags);

        var removed = course.Tags.Single(t => t.Id == shared);

        session.SetReadOnly(course, true);
        course.Tags.Remove(removed);
        course.Tags.Add(tag);
        session.SetReadOnly(course, false);
        course.Tags.Remove(tag);
        course.Tags.Add(removed);

        await session.Flush(api);

        await Assert.That(await TagsOfCourseAsync(first)).IsEqualTo("only,shared");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AHierarchyLinksOnEitherSide(SessionApi api)
    {
        await EnsureSchemaAsync();

        await using var source = OpenSource();
        var factory = CreateWriteFactory(source.DataSource);

        var (laptop, plain, kit) = (
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7()
        );

        var tag = Guid.CreateVersion7();

        await ExecuteAsync($"INSERT INTO m2m_tags VALUES ('{tag}', 'fragile', 0)");

        await using (var session = factory.OpenSession())
        {
            var added = new M2mLaptop(laptop);
            var owner = new M2mKit(kit);

            added.Tags.Add((await session.Get<M2mTag, Guid>(api, tag))!);
            owner.Laptops.Add(added);
            session.Add(added);
            session.Add(new M2mAsset(plain));
            session.Add(owner);

            await session.Flush(api);
        }

        // A link to a row of another class, which the subtype's select leaves out.
        await ExecuteAsync($"INSERT INTO m2m_kit_laptops VALUES ('{kit}', '{plain}')");

        await using (var session = factory.OpenSession())
        {
            var owner = (await session.Get<M2mKit, Guid>(api, kit))!;

            await session.Initialize(api, owner.Laptops);

            await Assert.That(owner.Laptops.Single().Id).IsEqualTo(laptop);

            await session.Initialize(api, owner.Laptops[0].Tags);

            await Assert.That(owner.Laptops[0].Tags.Single().Title).IsEqualTo("fragile");

            owner.Laptops[0].Tags.Clear();

            await session.Flush(api);
        }

        await Assert
            .That(
                await ScalarAsync(
                    $"SELECT count(*) FROM m2m_asset_tags WHERE asset_id = '{laptop}'"
                )
            )
            .IsEqualTo("0");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AReplacedTenantListDeletesOnlyItsOwnTenantsLinks(SessionApi api)
    {
        await EnsureSchemaAsync();

        var (tenant, other, account) = (Guid.NewGuid(), Guid.NewGuid(), Guid.CreateVersion7());
        var (old, fresh, foreign) = (Guid.CreateVersion7(), Guid.NewGuid(), Guid.NewGuid());

        await ExecuteAsync(
            $"""
            INSERT INTO m2m_tags VALUES ('{old}', 'old', 0), ('{fresh}', 'fresh', 0),
                ('{foreign}', 'foreign', 0);
            INSERT INTO m2m_accounts VALUES ('{account}', '{tenant}');
            INSERT INTO m2m_account_tags VALUES ('{account}', '{old}', '{tenant}'),
                ('{account}', '{foreign}', '{other}');
            """
        );

        // A role that does not own the join table, so row-level security checks its statements.
        await ExecuteAsync(
            """
            ALTER TABLE m2m_account_tags ENABLE ROW LEVEL SECURITY;
            DROP POLICY IF EXISTS by_tenant ON m2m_account_tags;
            CREATE POLICY by_tenant ON m2m_account_tags
                USING (tenant_id = current_setting('app.tenant', true)::uuid);
            """
        );

        var role = await LoginRole.CreateAsync(database.DataSource, static name =>
            $"GRANT SELECT, INSERT, UPDATE, DELETE ON m2m_accounts, m2m_tags, m2m_account_tags TO {name}"
        );

        var connection = new NpgsqlConnectionStringBuilder(database.ConnectionString)
        {
            Username = role.Name,
            Password = role.Password,
            Options = $"-c app.tenant={tenant}",
        }.ConnectionString;

        await using var restricted = new NpgsqlSlimDataSourceBuilder(connection)
            .EnableArrays()
            .Build();

        await using var session = CreateTenantFactory(restricted)
            .OpenSession(TenantIdentifier.From(tenant));

        var owner = (await session.Get<M2mAccount, Guid>(api, account))!;
        var tag = (await session.Get<M2mTag, Guid>(api, fresh))!;

        await session.Initialize(api, owner.Tags);

        owner.Replace([tag]);

        await session.Flush(api);

        await Assert
            .That(
                await ScalarAsync(
                    $"SELECT string_agg(t.title, ',' ORDER BY t.title) FROM m2m_account_tags j JOIN m2m_tags t ON t.id = j.tag_id WHERE j.account_id = '{account}'"
                )
            )
            .IsEqualTo("foreign,fresh");
    }

    private static SessionFactory CreateWriteFactory(NpgsqlDataSource dataSource) =>
        SessionFactory.Create(NpgsqlProvider.Create(dataSource), static catalog =>
        {
            catalog.Add<M2mPersonPersistence, M2mPerson, Guid, M2mPersonSnapshot>();
            catalog.Add<M2mAssetPersistence, M2mAsset, Guid, M2mAssetSnapshot>();
            catalog.AddSubclass<M2mAsset, M2mLaptop>(DiscriminatorFilter.Of("laptop"));
            catalog.Add<M2mKitPersistence, M2mKit, Guid, M2mKitSnapshot>();
            catalog.Add<M2mTagPersistence, M2mTag, Guid, M2mTagSnapshot>();
            catalog.Add<M2mCoursePersistence, M2mCourse, Guid, M2mCourseSnapshot>();
        });

    private async Task<Guid[]> SeedPeopleAsync(int count)
    {
        var ids = Enumerable.Range(0, count).Select(_ => Guid.CreateVersion7()).ToArray();

        foreach (var id in ids)
        {
            await ExecuteAsync($"INSERT INTO m2m_people VALUES ('{id}', 1)");
        }

        return ids;
    }

    private async Task<int> FriendsOfAsync(Guid person) =>
        int.Parse(
            (
                await ScalarAsync(
                    $"SELECT count(*) FROM m2m_friendships WHERE person_id = '{person}'"
                )
            )!,
            System.Globalization.CultureInfo.InvariantCulture
        );

    private Task<string?> TagsOfCourseAsync(Guid course) =>
        ScalarAsync(
            $"SELECT string_agg(t.title, ',' ORDER BY t.title) FROM m2m_course_tags j JOIN m2m_tags t ON t.id = j.tag_id WHERE j.id = '{course}'"
        );

    private async Task<string?> ScalarAsync(string sql)
    {
        await using var command = database.DataSource.CreateCommand(sql);

        var value = await command.ExecuteScalarAsync();

        return value is null or DBNull ? null : value.ToString();
    }
}
