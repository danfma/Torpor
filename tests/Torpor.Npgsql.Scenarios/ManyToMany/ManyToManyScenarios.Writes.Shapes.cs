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
    public async Task ACascadeSavesANewTargetWithItsLinkAndNoVersionBump(SessionApi api)
    {
        await EnsureSchemaAsync();

        var (playlist, tag) = (Guid.CreateVersion7(), Guid.CreateVersion7());

        await ExecuteAsync($"INSERT INTO m2m_playlists VALUES ('{playlist}', 1)");

        await using var source = OpenSource();
        await using var session = CreateWriteFactory(source.DataSource).OpenSession();

        var loaded = (await session.Get<M2mPlaylist, Guid>(api, playlist))!;

        await session.Initialize(api, loaded.Tags);
        loaded.Tags.Add(new M2mTag(tag, "new"));

        await session.Flush(api);

        await Assert
            .That(
                await ScalarAsync(
                    $"SELECT count(*) FROM m2m_playlist_tags l JOIN m2m_tags t ON t.id = l.tag_id WHERE l.playlist_id = '{playlist}'"
                )
            )
            .IsEqualTo("1");

        await Assert.That(loaded.Version).IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ACascadeDoesNotSaveALinkedTargetAgainAfterItsEviction(SessionApi api)
    {
        await EnsureSchemaAsync();

        var (playlist, linked) = (Guid.CreateVersion7(), Guid.CreateVersion7());

        await ExecuteAsync(
            $"""
            INSERT INTO m2m_playlists VALUES ('{playlist}', 1);
            INSERT INTO m2m_tags VALUES ('{linked}', 'kept', 0);
            INSERT INTO m2m_playlist_tags VALUES ('{playlist}', '{linked}');
            """
        );

        await using var source = OpenSource();
        await using var session = CreateWriteFactory(source.DataSource).OpenSession();

        var loaded = (await session.Get<M2mPlaylist, Guid>(api, playlist))!;

        await session.Initialize(api, loaded.Tags);
        session.Evict(loaded.Tags[0]);
        loaded.Tags.Add(new M2mTag(Guid.CreateVersion7(), "new"));

        await session.Flush(api);

        await Assert
            .That(
                await ScalarAsync(
                    $"SELECT count(*) FROM m2m_playlist_tags WHERE playlist_id = '{playlist}'"
                )
            )
            .IsEqualTo("2");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ACascadeRefusesANullMemberWithoutWriting(SessionApi api)
    {
        await EnsureSchemaAsync();

        var playlist = Guid.CreateVersion7();

        await ExecuteAsync($"INSERT INTO m2m_playlists VALUES ('{playlist}', 1)");

        await using var source = OpenSource();
        await using var session = CreateWriteFactory(source.DataSource).OpenSession();

        var loaded = (await session.Get<M2mPlaylist, Guid>(api, playlist))!;

        await session.Initialize(api, loaded.Tags);
        loaded.Tags.Add(new M2mTag(Guid.CreateVersion7(), "new"));
        loaded.Tags.Add(null!);

        await Assert.That(async () => await session.Flush(api)).Throws<InvalidOperationException>();

        await Assert
            .That(
                await ScalarAsync(
                    $"SELECT count(*) FROM m2m_playlist_tags WHERE playlist_id = '{playlist}'"
                )
            )
            .IsEqualTo("0");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ATargetWhoseSharedColumnDiffersIsRefusedWithoutWriting(SessionApi api)
    {
        await EnsureSchemaAsync();

        var branch = Random.Shared.Next(3_000_000, 4_000_000);
        var other = branch + 1_000_000;

        await ExecuteAsync(
            $"""
            INSERT INTO m2m_shelves VALUES ({branch}, 1);
            INSERT INTO m2m_books VALUES ({other}, 9, 'nine');
            """
        );

        await using var source = OpenSource();
        await using var session = CreateFactory(source.DataSource).OpenSession();

        var shelf = (await session.Get<M2mShelf, M2mShelfKey>(api, new M2mShelfKey(branch, 1)))!;

        var book = (await session.Get<M2mBook, M2mBookKey>(api, new M2mBookKey(other, 9)))!;

        shelf.Books.Add(book);

        await Assert.That(async () => await session.Flush(api)).Throws<InvalidOperationException>();

        await Assert
            .That(
                await ScalarAsync(
                    $"SELECT count(*) FROM m2m_shelf_books WHERE branch IN ({branch}, {other})"
                )
            )
            .IsEqualTo("0");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnotherTenantsTargetIsRefusedWithoutWriting(SessionApi api)
    {
        await EnsureSchemaAsync();

        var (tenant, other) = (Guid.NewGuid(), Guid.NewGuid());
        var (project, member) = (Guid.CreateVersion7(), Guid.CreateVersion7());

        await ExecuteAsync(
            $"""
            INSERT INTO m2m_projects VALUES ('{project}', '{tenant}');
            INSERT INTO m2m_members VALUES ('{member}', '{other}', 'theirs');
            """
        );

        await using var source = OpenSource();
        var factory = CreateTenantFactory(source.DataSource);

        await using var theirs = factory.OpenSession(TenantIdentifier.From(other));
        await using var mine = factory.OpenSession(TenantIdentifier.From(tenant));

        var foreign = (await theirs.Get<M2mMember, Guid>(api, member))!;
        var owner = (await mine.Get<M2mProject, Guid>(api, project))!;

        owner.Members.Add(foreign);

        await Assert.That(async () => await mine.Flush(api)).Throws<TenantMismatchException>();

        await Assert
            .That(
                await ScalarAsync(
                    $"SELECT count(*) FROM m2m_project_members WHERE project_id = '{project}'"
                )
            )
            .IsEqualTo("0");
    }

    // A batch load would take the other owner too, whose evicted link it could hide.
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ABatchLeavesOutAnOwnerWithTheLinkOfAnEvictedTarget(SessionApi api)
    {
        await EnsureSchemaAsync();

        var ids = await SeedPeopleAsync(3);

        await using var source = OpenSource();
        await using var session = CreateWriteFactory(source.DataSource).OpenSession();

        var first = (await session.Get<M2mPerson, Guid>(api, ids[0]))!;
        var second = (await session.Get<M2mPerson, Guid>(api, ids[1]))!;
        var target = (await session.Get<M2mPerson, Guid>(api, ids[2]))!;

        second.Friends.Add(target);
        session.Evict(target);

        await session.Initialize(api, first.Friends);
        await session.Flush(api);

        await Assert.That(await FriendsOfAsync(ids[1])).IsEqualTo(1);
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
}
