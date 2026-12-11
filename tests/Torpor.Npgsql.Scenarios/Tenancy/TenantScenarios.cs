using System;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Testing.Publishing.Tenancy;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.Tenancy;

/// <summary>Overlapping database keys, real composite foreign keys and the same tests in JIT/AOT.</summary>
public abstract class TenantScenarios(ScenarioDatabase database)
{
    internal const string Ddl = """
        CREATE TABLE IF NOT EXISTS tenant_folders (
            id uuid NOT NULL, tenant_id uuid NOT NULL, title text NOT NULL, version integer NOT NULL,
            PRIMARY KEY (tenant_id, id)
        );
        CREATE TABLE IF NOT EXISTS tenant_documents (
            id uuid NOT NULL, tenant_id uuid NOT NULL, title text NOT NULL, folder_id uuid NOT NULL,
            PRIMARY KEY (tenant_id, id),
            FOREIGN KEY (tenant_id, folder_id) REFERENCES tenant_folders (tenant_id, id)
        );
        """;

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task OverlappingGetListUniqueAndCountStayInTheOpeningTenant(SessionApi api)
    {
        var fixture = await SeedAsync();
        var factory = Factory();

        foreach (var tenant in new[] { fixture.A, fixture.B })
        {
            await using var session = factory.OpenSession(TenantIdentifier.From(tenant));
            var folder = (await session.Get<TenantFolder, Guid>(api, fixture.Folder))!;
            var expected = tenant == fixture.A ? "A" : "B";

            await Assert.That(folder.Tenant).IsEqualTo(tenant);
            await Assert.That(folder.Title).IsEqualTo(expected);
            var query = session
                .Query<TenantFolder>()
                .Where(TenantFolderColumns.Id.Eq(fixture.Folder));
            var list = api == SessionApi.Async ? await query.ListAsync() : query.List();
            var unique =
                api == SessionApi.Async ? await query.UniqueResultAsync() : query.UniqueResult();
            var count = api == SessionApi.Async ? await query.CountAsync() : query.Count();

            await Assert.That(list.Count).IsEqualTo(1);
            await Assert.That(list[0]).IsSameReferenceAs(folder);
            await Assert.That(unique).IsSameReferenceAs(folder);
            await Assert.That(count).IsEqualTo(1L);
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CountAndPagingApplyTenantBeforeCardinality(SessionApi api)
    {
        var fixture = await SeedAsync();
        await using var session = Factory().OpenSession(TenantIdentifier.From(fixture.B));
        var query = session
            .Query<TenantFolder>()
            .Where(
                Restrictions.Or(
                    TenantFolderColumns.Id.Eq(fixture.Folder),
                    TenantFolderColumns.Id.Eq(fixture.Folder)
                )
            )
            .OrderBy(TenantFolderColumns.Title)
            .Take(1);
        var count = api == SessionApi.Async ? await query.CountAsync() : query.Count();
        await Assert.That(count).IsEqualTo(1L);
        var page = api == SessionApi.Async ? await query.ListAsync() : query.List();

        await Assert.That(page.Count).IsEqualTo(1);
        await Assert.That(page[0].Title).IsEqualTo("B");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task InsertsFillOwnershipIncludingCascadedChildren(SessionApi api)
    {
        var tenant = Guid.NewGuid();
        var folder = new TenantFolder(Guid.NewGuid(), "inserted");
        var child = new TenantDocument(Guid.NewGuid(), "child");
        folder.Add(child);
        await using var session = Factory().OpenSession(TenantIdentifier.From(tenant));
        session.Add(folder);
        await Assert.That(folder.Tenant).IsEqualTo(tenant);
        await session.Flush(api);
        await Assert.That(child.Tenant).IsEqualTo(tenant);
        await Assert.That(await CountAsync("tenant_folders", folder.Id, tenant)).IsEqualTo(1L);
        await Assert.That(await CountAsync("tenant_documents", child.Id, tenant)).IsEqualTo(1L);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task UnversionedUpdatesAndDeletesDoNotTouchTheOverlappingForeignRow(SessionApi api)
    {
        var fixture = await SeedAsync();
        await using (var session = Factory().OpenSession(TenantIdentifier.From(fixture.A)))
        {
            var document = (await session.Get<TenantDocument, Guid>(api, fixture.Document))!;
            document.Retitle("changed A");
            await session.Flush(api);
            session.Delete(document);
            await session.Flush(api);
        }

        await Assert
            .That(await CountAsync("tenant_documents", fixture.Document, fixture.A))
            .IsEqualTo(0L);
        await Assert
            .That(await TitleAsync("tenant_documents", fixture.Document, fixture.B))
            .IsEqualTo("B child");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ForeignAndMissingDetachedDeletesFailClosed(SessionApi api)
    {
        var fixture = await SeedAsync();
        await using var session = Factory().OpenSession(TenantIdentifier.From(fixture.A));
        var foreign = new TenantDocument(fixture.Document, "foreign", fixture.B);

        await Assert.That(() => session.Delete(foreign)).ThrowsExactly<TenantMismatchException>();
        session.Delete(new TenantDocument(Guid.NewGuid(), "missing", fixture.A));
        await Assert
            .That(async () => await session.Flush(api))
            .ThrowsExactly<StaleObjectStateException>();
        await Assert
            .That(await TitleAsync("tenant_documents", fixture.Document, fixture.B))
            .IsEqualTo("B child");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DetachedDeletesWithoutATenantStayInTheOpeningTenant(SessionApi api)
    {
        var fixture = await SeedAsync();
        var foreignOnly = Guid.NewGuid();

        await ExecuteAsync(
            "INSERT INTO tenant_documents VALUES ($1, $2, $3, $4)",
            foreignOnly,
            fixture.B,
            "B only",
            fixture.Folder
        );

        await using (var session = Factory().OpenSession(TenantIdentifier.From(fixture.A)))
        {
            // The tenant has a private setter: the caller knows only the identifier.
            session.Delete(new TenantDocument(fixture.Document, "deleted by id"));
            await session.Flush(api);
        }

        await Assert
            .That(await CountAsync("tenant_documents", fixture.Document, fixture.A))
            .IsEqualTo(0L);

        await Assert
            .That(await TitleAsync("tenant_documents", fixture.Document, fixture.B))
            .IsEqualTo("B child");

        await using (var session = Factory().OpenSession(TenantIdentifier.From(fixture.A)))
        {
            session.Delete(new TenantDocument(foreignOnly, "another tenant's id"));

            await Assert
                .That(async () => await session.Flush(api))
                .ThrowsExactly<StaleObjectStateException>();
        }

        await Assert
            .That(await TitleAsync("tenant_documents", foreignOnly, fixture.B))
            .IsEqualTo("B only");

        await using (var session = Factory().OpenSession(TenantIdentifier.From(fixture.A)))
        {
            // An unseen owner: its delete cascade loads and deletes only this tenant's children.
            session.Delete(new TenantFolder(fixture.Folder, "deleted by id"));
            await session.Flush(api);
        }

        await Assert
            .That(await CountAsync("tenant_folders", fixture.Folder, fixture.A))
            .IsEqualTo(0L);

        await Assert
            .That(await CountAsync("tenant_folders", fixture.Folder, fixture.B))
            .IsEqualTo(1L);

        await Assert
            .That(await CountAsync("tenant_documents", fixture.Document, fixture.B))
            .IsEqualTo(1L);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AForeignOnlyIdentifierCannotSatisfyGetOrDetachedDelete(SessionApi api)
    {
        var fixture = await SeedAsync();
        await ExecuteAsync(
            "DELETE FROM tenant_documents WHERE id = $1 AND tenant_id = $2",
            fixture.Document,
            fixture.A
        );
        await using var session = Factory().OpenSession(TenantIdentifier.From(fixture.A));
        await Assert.That(await session.Get<TenantDocument, Guid>(api, fixture.Document)).IsNull();
        session.Delete(new TenantDocument(fixture.Document, "claims A", fixture.A));
        await Assert
            .That(async () => await session.Flush(api))
            .ThrowsExactly<StaleObjectStateException>();
        await Assert
            .That(await TitleAsync("tenant_documents", fixture.Document, fixture.B))
            .IsEqualTo("B child");
    }

    [Test]
    public async Task AnIdOnlyReferenceToAForeignTenantIsNotFound()
    {
        var fixture = await SeedAsync();
        var foreignOnly = Guid.NewGuid();
        await ExecuteAsync(
            "INSERT INTO tenant_folders VALUES ($1, $2, $3, 0)",
            foreignOnly,
            fixture.B,
            "foreign only"
        );
        await using var session = Factory().OpenSession(TenantIdentifier.From(fixture.A));
        session.FlushMode = FlushMode.Manual;
        var document = new TenantDocument(Guid.NewGuid(), "unflushed");
        document.PointAt(foreignOnly);
        session.Add(document);
        await Assert.That(await session.GetAsync<TenantFolder, Guid>(document.Folder.Key)).IsNull();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task InitializingAnIdOnlyReferenceToAForeignTenantIsNotFoundAndSaysSo(
        SessionApi api
    )
    {
        var fixture = await SeedAsync();
        var foreignOnly = Guid.NewGuid();
        await ExecuteAsync(
            "INSERT INTO tenant_folders VALUES ($1, $2, $3, 0)",
            foreignOnly,
            fixture.B,
            "foreign only"
        );
        await using var session = Factory().OpenSession(TenantIdentifier.From(fixture.A));
        session.FlushMode = FlushMode.Manual;
        var document = new TenantDocument(Guid.NewGuid(), "unflushed");
        document.PointAt(foreignOnly);
        session.Add(document);

        await Assert
            .That(async () =>
                await session.Initialize(api, document, TenantDocumentAssociations.Folder)
            )
            .ThrowsExactly<ObjectNotFoundException>()
            .WithMessageContaining("is visible to this session");
        await Assert.That(document.Folder.IsLoaded).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task InitializingAReferenceUsesTheSessionsFixedTenant(SessionApi api)
    {
        var fixture = await SeedAsync();
        var factory = Factory();
        foreach (var tenant in new[] { fixture.A, fixture.B })
        {
            await using var session = factory.OpenSession(TenantIdentifier.From(tenant));
            var document = (await session.Get<TenantDocument, Guid>(api, fixture.Document))!;

            await session.Initialize(api, document, TenantDocumentAssociations.Folder);

            await Assert.That(document.Folder.Target.Tenant).IsEqualTo(tenant);
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARowMovedToAnotherTenantRefusesThePendingUpdate(SessionApi api)
    {
        var fixture = await SeedAsync();
        await using var session = Factory().OpenSession(TenantIdentifier.From(fixture.A));
        var document = (await session.Get<TenantDocument, Guid>(api, fixture.Document))!;
        // Remove A's row externally; B's equal identifier must not satisfy the checked UPDATE.
        await ExecuteAsync(
            "DELETE FROM tenant_documents WHERE id = $1 AND tenant_id = $2",
            fixture.Document,
            fixture.A
        );
        document.Retitle("must not reach B");
        await Assert
            .That(async () => await session.Flush(api))
            .ThrowsExactly<StaleObjectStateException>();
        await Assert
            .That(await TitleAsync("tenant_documents", fixture.Document, fixture.B))
            .IsEqualTo("B child");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ReferencesAndCollectionsUseTheSameFixedTenant(SessionApi api)
    {
        var fixture = await SeedAsync();
        var factory = Factory();
        foreach (var tenant in new[] { fixture.A, fixture.B })
        {
            await using var session = factory.OpenSession(TenantIdentifier.From(tenant));
            var document = (await session.Get<TenantDocument, Guid>(api, fixture.Document))!;
            var folder = (await session.Get<TenantFolder, Guid>(api, document.Folder.Key))!;
            await Assert.That(folder.Tenant).IsEqualTo(tenant);
            if (api == SessionApi.Async)
                await session.InitializeAsync(folder.Documents);
            else
                session.Initialize(folder.Documents);
            await Assert.That(folder.Documents.Count()).IsEqualTo(1);
            await Assert.That(folder.Documents.Single()).IsSameReferenceAs(document);
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ManyFoldersOfOneTenantEachLoadOnlyTheirOwnTenantsDocuments(SessionApi api)
    {
        var fixture = await SeedAsync();
        var other = (Folder: Guid.NewGuid(), Document: Guid.NewGuid());

        foreach (var (tenant, title) in new[] { (fixture.A, "A"), (fixture.B, "B") })
        {
            await ExecuteAsync(
                "INSERT INTO tenant_folders VALUES ($1, $2, $3, 0)",
                other.Folder,
                tenant,
                title + " second"
            );

            await ExecuteAsync(
                "INSERT INTO tenant_documents VALUES ($1, $2, $3, $4)",
                other.Document,
                tenant,
                title + " second child",
                other.Folder
            );
        }

        await using var session = Factory().OpenSession(TenantIdentifier.From(fixture.A));

        var query = session
            .Query<TenantFolder>()
            .Where(TenantFolderColumns.Id.In(fixture.Folder, other.Folder))
            .OrderBy(TenantFolderColumns.Title);

        var folders = api == SessionApi.Async ? await query.ListAsync() : query.List();

        foreach (var folder in folders)
        {
            await session.Initialize(api, folder.Documents);
        }

        await Assert.That(folders.Count).IsEqualTo(2);
        await Assert.That(folders[0].Documents.Single().Title).IsEqualTo("A child");
        await Assert.That(folders[1].Documents.Single().Title).IsEqualTo("A second child");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task UnseenOwnerDeleteCascadesOnlyInsideItsTenant(SessionApi api)
    {
        var fixture = await SeedAsync();
        await using var session = Factory().OpenSession(TenantIdentifier.From(fixture.A));
        // Seeded version is zero, as is this detached owner.
        session.Delete(new TenantFolder(fixture.Folder, "detached", fixture.A));
        await session.Flush(api);
        await Assert
            .That(await CountAsync("tenant_folders", fixture.Folder, fixture.A))
            .IsEqualTo(0L);
        await Assert
            .That(await CountAsync("tenant_documents", fixture.Document, fixture.A))
            .IsEqualTo(0L);
        await Assert
            .That(await CountAsync("tenant_folders", fixture.Folder, fixture.B))
            .IsEqualTo(1L);
        await Assert
            .That(await CountAsync("tenant_documents", fixture.Document, fixture.B))
            .IsEqualTo(1L);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task VersionAndTenantMustBothMatchBeforeAnUpdate(SessionApi api)
    {
        var fixture = await SeedAsync();
        var factory = Factory();
        await using var stale = factory.OpenSession(TenantIdentifier.From(fixture.A));
        var original = (await stale.Get<TenantFolder, Guid>(api, fixture.Folder))!;
        await using (var winner = factory.OpenSession(TenantIdentifier.From(fixture.A)))
        {
            var current = (await winner.Get<TenantFolder, Guid>(api, fixture.Folder))!;
            current.Retitle("winner A");
            await winner.Flush(api);
            await Assert.That(current.Version).IsEqualTo(1);
        }
        original.Retitle("stale A");
        await Assert
            .That(async () => await stale.Flush(api))
            .ThrowsExactly<StaleObjectStateException>();
        await Assert.That(original.Version).IsEqualTo(0);
        await Assert
            .That(await TitleAsync("tenant_folders", fixture.Folder, fixture.A))
            .IsEqualTo("winner A");
        await Assert
            .That(await TitleAsync("tenant_folders", fixture.Folder, fixture.B))
            .IsEqualTo("B");
    }

    private SessionFactory Factory() =>
        SessionFactory.Create(NpgsqlProvider.Create(database.DataSource), catalog =>
        {
            catalog.Add<TenantFolderPersistence, TenantFolder, Guid, TenantFolderSnapshot>();
            catalog.Add<TenantDocumentPersistence, TenantDocument, Guid, TenantDocumentSnapshot>();
        });

    private async Task<(Guid A, Guid B, Guid Folder, Guid Document)> SeedAsync()
    {
        var fixture = (
            A: Guid.NewGuid(),
            B: Guid.NewGuid(),
            Folder: Guid.NewGuid(),
            Document: Guid.NewGuid()
        );
        foreach (var (tenant, title) in new[] { (fixture.A, "A"), (fixture.B, "B") })
        {
            await ExecuteAsync(
                "INSERT INTO tenant_folders VALUES ($1, $2, $3, 0)",
                fixture.Folder,
                tenant,
                title
            );
            await ExecuteAsync(
                "INSERT INTO tenant_documents VALUES ($1, $2, $3, $4)",
                fixture.Document,
                tenant,
                title + " child",
                fixture.Folder
            );
        }
        return fixture;
    }

    private async Task ExecuteAsync(string sql, params object[] parameters)
    {
        await using var command = database.DataSource.CreateCommand(sql);
        foreach (var parameter in parameters)
            command.Parameters.Add(new NpgsqlParameter { Value = parameter });
        await command.ExecuteNonQueryAsync();
    }

    private async Task<long> CountAsync(string table, Guid id, Guid tenant)
    {
        await using var command = database.DataSource.CreateCommand(
            $"SELECT COUNT(*) FROM {table} WHERE id = $1 AND tenant_id = $2"
        );
        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });
        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = tenant });
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private async Task<string> TitleAsync(string table, Guid id, Guid tenant)
    {
        await using var command = database.DataSource.CreateCommand(
            $"SELECT title FROM {table} WHERE id = $1 AND tenant_id = $2"
        );
        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });
        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = tenant });
        return (string)(await command.ExecuteScalarAsync())!;
    }
}
