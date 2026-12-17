using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.Tenancy;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Testing.Publishing.Tenancy;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.Stateless;

/// <summary>
/// Tenant isolation for stateless reads against a real PostgreSQL (ADR-0033, Decisions 3 and 5;
/// ADR-0013): two tenants hold rows with overlapping identifiers as well as tenant-exclusive rows,
/// and <c>Get</c>, <c>Refresh</c>, <c>Query</c> (including <c>Fetch</c> for one and several
/// reference keys), and <c>CreateSQLQuery</c> only ever read rows of the opening tenant. A suite
/// inherits these scenarios with <c>[InheritsTests]</c> and supplies the database, so they run
/// under JIT and Native AOT. Every scenario draws fresh tenant identifiers so tests run in parallel.
/// </summary>
public abstract class StatelessTenantReadScenarios(ScenarioDatabase database)
{
    private const int SharedCount = 3;

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GetAndRefreshReadOnlyTheOpeningTenantsRowsAndHideForeignOnes(SessionApi api)
    {
        var world = await SeedWorldAsync();

        await using var source = ObservedDataSource.Open(database, "stateless-tenant-read");
        await using var session = Factory(source.DataSource)
            .OpenStatelessSession(TenantIdentifier.From(world.Mine));

        var mine = await session.Get<TenantFolder, Guid>(api, world.SharedFolders[0]);

        await Assert.That(mine).IsNotNull();
        await Assert.That(mine!.Tenant).IsEqualTo(world.Mine);
        await Assert.That(mine.Title).IsEqualTo("mine folder 0");

        // A row that belongs only to the other tenant is invisible.
        await Assert
            .That(await session.Get<TenantFolder, Guid>(api, world.ForeignOnlyFolder))
            .IsNull();

        // Update both tenants' rows with the same identifier externally; Refresh reloads only Mine's.
        await ExecuteAsync(
            "UPDATE tenant_folders SET title = $1, version = version + 1 WHERE id = $2 AND tenant_id = $3",
            "mine updated",
            world.SharedFolders[0],
            world.Mine
        );

        await ExecuteAsync(
            "UPDATE tenant_folders SET title = $1, version = version + 1 WHERE id = $2 AND tenant_id = $3",
            "theirs updated",
            world.SharedFolders[0],
            world.Theirs
        );

        await session.Refresh(api, mine);

        await Assert.That(mine.Title).IsEqualTo("mine updated");
        await Assert.That(mine.Version).IsEqualTo(1);
        await Assert.That(mine.Tenant).IsEqualTo(world.Mine);

        var foreignOnlyInstance = new TenantFolder(
            world.ForeignOnlyFolder,
            "untouched",
            world.Mine
        );

        await Assert
            .That(async () => await session.Refresh(api, foreignOnlyInstance))
            .Throws<ObjectNotFoundException>()
            .WithMessageContaining("cannot be refreshed");

        await Assert.That(foreignOnlyInstance.Title).IsEqualTo("untouched");
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task QueryAndReferenceFetchReturnOnlyTheOpeningTenantsRowsForOneAndSeveralKeys(
        SessionApi api
    )
    {
        var world = await SeedWorldAsync();

        await using var source = ObservedDataSource.Open(database, "stateless-tenant-read");
        await using var session = Factory(source.DataSource)
            .OpenStatelessSession(TenantIdentifier.From(world.Mine));

        var folderCriteria = session
            .Query<TenantFolder>()
            .Where(
                Restrictions.Or(
                    TenantFolderColumns.Id.Eq(world.SharedFolders[0]),
                    TenantFolderColumns.Id.Eq(world.ForeignOnlyFolder)
                )
            );

        await Assert.That(await Count(folderCriteria, api)).IsEqualTo(1L);

        var listedFolders = await List(folderCriteria, api);

        await Assert.That(listedFolders.Count).IsEqualTo(1);
        await Assert.That(listedFolders[0].Tenant).IsEqualTo(world.Mine);
        await Assert.That(listedFolders[0].Title).IsEqualTo("mine folder 0");

        var uniqueFolder = await UniqueResult(folderCriteria, api);

        await Assert.That(uniqueFolder!.Tenant).IsEqualTo(world.Mine);

        // Fetch of one overlapping folder key across two documents returns only Mine's folder.
        var oneKeyDocs = await List(
            session
                .Query<TenantDocument>()
                .Where(
                    TenantDocumentColumns.Id.In(
                        world.SharedDocuments[0],
                        world.SharedDocuments[1],
                        world.ForeignOnlyDocument
                    )
                )
                .OrderBy(TenantDocumentColumns.Title)
                .Fetch(TenantDocumentAssociations.Folder),
            api
        );

        await Assert
            .That(
                oneKeyDocs
                    .Select(document => document.Id)
                    .SequenceEqual([world.SharedDocuments[0], world.SharedDocuments[1]])
            )
            .IsTrue();
        await Assert.That(oneKeyDocs.All(document => document.Tenant == world.Mine)).IsTrue();
        await Assert.That(oneKeyDocs.All(document => document.Folder.IsLoaded)).IsTrue();
        await Assert
            .That(oneKeyDocs.All(document => document.Folder.Target.Tenant == world.Mine))
            .IsTrue();
        await Assert.That(oneKeyDocs[0].Folder.Target.Title).IsEqualTo("mine folder 0");
        await Assert
            .That(oneKeyDocs[0].Folder.Target)
            .IsSameReferenceAs(oneKeyDocs[1].Folder.Target);

        // Fetch of several overlapping folder keys excludes foreign rows and hydrates Mine's targets.
        var manyKeyDocs = await List(
            session
                .Query<TenantDocument>()
                .Where(
                    TenantDocumentColumns.Id.In(
                        world.SharedDocuments[0],
                        world.SharedDocuments[1],
                        world.SharedDocuments[2],
                        world.SharedDocuments[3],
                        world.ForeignOnlyDocument
                    )
                )
                .OrderBy(TenantDocumentColumns.Title)
                .Fetch(TenantDocumentAssociations.Folder),
            api
        );

        await Assert
            .That(manyKeyDocs.Select(document => document.Id).SequenceEqual(world.SharedDocuments))
            .IsTrue();
        await Assert.That(manyKeyDocs.All(document => document.Tenant == world.Mine)).IsTrue();
        await Assert.That(manyKeyDocs.All(document => document.Folder.IsLoaded)).IsTrue();
        await Assert
            .That(manyKeyDocs.All(document => document.Folder.Target.Tenant == world.Mine))
            .IsTrue();
        await Assert
            .That(
                manyKeyDocs
                    .Select(document => document.Folder.Target.Title)
                    .SequenceEqual([
                        "mine folder 0",
                        "mine folder 0",
                        "mine folder 1",
                        "mine folder 2",
                    ])
            )
            .IsTrue();
        await Assert
            .That(manyKeyDocs[0].Folder.Target)
            .IsSameReferenceAs(manyKeyDocs[1].Folder.Target);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CollectionFetchReturnsOnlyTheOpeningTenantsDocumentsForOneAndSeveralFolders(
        SessionApi api
    )
    {
        var world = await SeedWorldAsync();

        // Single folder uses scalar select and filters out the foreign tenant sharing the same folder id.
        await using (var singleSource = ObservedDataSource.Open(database, "stateless-tenant-col"))
        await using (
            var session = Factory(singleSource.DataSource)
                .OpenStatelessSession(TenantIdentifier.From(world.Mine))
        )
        {
            var single = (
                await UniqueResult(
                    session
                        .Query<TenantFolder>()
                        .Where(TenantFolderColumns.Id.Eq(world.SharedFolders[0]))
                        .Fetch(TenantFolderAssociations.Documents),
                    api
                )
            )!;

            var docs = (IList<TenantDocument>)single.Documents;

            await Assert.That(LazyCollections.IsInitialized(single.Documents)).IsTrue();
            await Assert.That(docs.IsReadOnly).IsTrue();
            await Assert.That(docs.Count).IsEqualTo(2);
            await Assert.That(docs.All(doc => doc.Tenant == world.Mine)).IsTrue();
            await Assert
                .That(
                    docs.All(doc =>
                        doc.Folder.IsLoaded && ReferenceEquals(doc.Folder.Target, single)
                    )
                )
                .IsTrue();
            await Assert
                .That(() => docs.Add(new TenantDocument(Guid.NewGuid(), "extra", world.Mine)))
                .Throws<InvalidOperationException>()
                .WithMessageContaining("stateless session, which never writes collection changes");
        }

        // Several folders use ANY($1) and return only Mine's documents across shared folder ids.
        await using var batchSource = ObservedDataSource.Open(database, "stateless-tenant-col");
        await using var batchSession = Factory(batchSource.DataSource)
            .OpenStatelessSession(TenantIdentifier.From(world.Mine));

        var folders = await List(
            batchSession
                .Query<TenantFolder>()
                .Where(
                    TenantFolderColumns.Id.In(
                        world.SharedFolders[0],
                        world.SharedFolders[1],
                        world.SharedFolders[2],
                        world.ForeignOnlyFolder
                    )
                )
                .OrderBy(TenantFolderColumns.Title)
                .Fetch(TenantFolderAssociations.Documents),
            api
        );

        await Assert
            .That(folders.Select(folder => folder.Id).SequenceEqual(world.SharedFolders))
            .IsTrue();
        await Assert.That(folders[0].Documents.Count()).IsEqualTo(2);
        await Assert.That(folders[1].Documents.Count()).IsEqualTo(1);
        await Assert.That(folders[2].Documents.Count()).IsEqualTo(1);
        await Assert
            .That(
                folders.All(folder =>
                    LazyCollections.IsInitialized(folder.Documents)
                    && ((IList<TenantDocument>)folder.Documents).IsReadOnly
                    && folder.Documents.All(doc =>
                        doc.Tenant == world.Mine
                        && doc.Folder.IsLoaded
                        && ReferenceEquals(doc.Folder.Target, folder)
                    )
                )
            )
            .IsTrue();

        // UpdateMultiple accepts the fetched read-only collection directly without any cast.
        foreach (var doc in folders[0].Documents)
        {
            doc.Retitle($"updated-{doc.Title}");
        }

        await batchSession.UpdateMultiple(api, folders[0].Documents);

        await using var verifySource = ObservedDataSource.Open(database, "stateless-tenant-col");
        await using var verifySession = Factory(verifySource.DataSource)
            .OpenStatelessSession(TenantIdentifier.From(world.Mine));

        var reloaded = (
            await UniqueResult(
                verifySession
                    .Query<TenantFolder>()
                    .Where(TenantFolderColumns.Id.Eq(world.SharedFolders[0]))
                    .Fetch(TenantFolderAssociations.Documents),
                api
            )
        )!;

        await Assert
            .That(
                reloaded.Documents.All(doc =>
                    doc.Title.StartsWith("updated-", StringComparison.Ordinal)
                )
            )
            .IsTrue();

        await using var foreignVerify = Factory(verifySource.DataSource)
            .OpenStatelessSession(TenantIdentifier.From(world.Theirs));
        var foreignFolder = (
            await UniqueResult(
                foreignVerify
                    .Query<TenantFolder>()
                    .Where(TenantFolderColumns.Id.Eq(world.SharedFolders[0]))
                    .Fetch(TenantFolderAssociations.Documents),
                api
            )
        )!;

        await Assert
            .That(
                foreignFolder.Documents.All(doc =>
                    !doc.Title.StartsWith("updated-", StringComparison.Ordinal)
                )
            )
            .IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CreateSqlQueryReadsTheOpeningTenantsRowsAndRefusesAForeignRow(SessionApi api)
    {
        var world = await SeedWorldAsync();

        await using var source = ObservedDataSource.Open(database, "stateless-tenant-read");
        await using var session = Factory(source.DataSource)
            .OpenStatelessSession(TenantIdentifier.From(world.Mine));

        var folders = await session
            .CreateSQLQuery(
                $"SELECT * FROM tenant_folders WHERE tenant_id = {world.Mine} AND id IN ({world.SharedFolders[0]}, {world.SharedFolders[1]}) ORDER BY title"
            )
            .AddEntity<TenantFolder>()
            .List(api);

        await Assert
            .That(
                folders
                    .Select(folder => folder.Id)
                    .SequenceEqual([world.SharedFolders[0], world.SharedFolders[1]])
            )
            .IsTrue();
        await Assert.That(folders.All(folder => folder.Tenant == world.Mine)).IsTrue();

        await Assert
            .That(async () =>
                await session
                    .CreateSQLQuery(
                        $"SELECT * FROM tenant_folders WHERE id = {world.ForeignOnlyFolder}"
                    )
                    .AddEntity<TenantFolder>()
                    .List(api)
            )
            .Throws<TenantMismatchException>();

        await Assert
            .That(async () =>
                await session
                    .CreateSQLQuery(
                        $"SELECT * FROM tenant_folders WHERE id = {world.ForeignOnlyFolder}"
                    )
                    .AddEntity<TenantFolder>()
                    .UniqueResult(api)
            )
            .Throws<TenantMismatchException>();

        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    private static SessionFactory Factory(NpgsqlDataSource dataSource) =>
        SessionFactory.Create(NpgsqlProvider.Create(dataSource), static catalog =>
        {
            catalog.Add<TenantFolderPersistence, TenantFolder, Guid, TenantFolderSnapshot>();
            catalog.Add<TenantDocumentPersistence, TenantDocument, Guid, TenantDocumentSnapshot>();
        });

    private async Task<World> SeedWorldAsync()
    {
        var mine = Guid.NewGuid();
        var theirs = Guid.NewGuid();
        var sharedFolders = Enumerable.Range(0, SharedCount).Select(_ => Guid.NewGuid()).ToArray();
        var sharedDocuments = Enumerable.Range(0, 4).Select(_ => Guid.NewGuid()).ToArray();
        var foreignOnlyFolder = Guid.NewGuid();
        var foreignOnlyDocument = Guid.NewGuid();

        foreach (var (tenant, prefix) in new[] { (mine, "mine"), (theirs, "theirs") })
        {
            for (var index = 0; index < sharedFolders.Length; index++)
            {
                await ExecuteAsync(
                    "INSERT INTO tenant_folders VALUES ($1, $2, $3, 0)",
                    sharedFolders[index],
                    tenant,
                    $"{prefix} folder {index}"
                );
            }

            // Documents 0 and 1 share folder 0; documents 2 and 3 point to folders 1 and 2.
            Guid[] docFolders =
            [
                sharedFolders[0],
                sharedFolders[0],
                sharedFolders[1],
                sharedFolders[2],
            ];

            for (var index = 0; index < sharedDocuments.Length; index++)
            {
                await ExecuteAsync(
                    "INSERT INTO tenant_documents VALUES ($1, $2, $3, $4)",
                    sharedDocuments[index],
                    tenant,
                    $"doc {index}",
                    docFolders[index]
                );
            }
        }

        await ExecuteAsync(
            "INSERT INTO tenant_folders VALUES ($1, $2, $3, 0)",
            foreignOnlyFolder,
            theirs,
            "theirs only folder"
        );

        await ExecuteAsync(
            "INSERT INTO tenant_documents VALUES ($1, $2, $3, $4)",
            foreignOnlyDocument,
            theirs,
            "theirs only doc",
            foreignOnlyFolder
        );

        return new World(
            mine,
            theirs,
            sharedFolders,
            sharedDocuments,
            foreignOnlyFolder,
            foreignOnlyDocument
        );
    }

    private static async ValueTask<IList<TEntity>> List<TEntity>(
        ICriteria<TEntity> criteria,
        SessionApi api
    )
        where TEntity : class =>
        api == SessionApi.Sync ? criteria.List() : await criteria.ListAsync();

    private static async ValueTask<TEntity?> UniqueResult<TEntity>(
        ICriteria<TEntity> criteria,
        SessionApi api
    )
        where TEntity : class =>
        api == SessionApi.Sync ? criteria.UniqueResult() : await criteria.UniqueResultAsync();

    private static async ValueTask<long> Count<TEntity>(ICriteria<TEntity> criteria, SessionApi api)
        where TEntity : class =>
        api == SessionApi.Sync ? criteria.Count() : await criteria.CountAsync();

    private async Task ExecuteAsync(string sql, params object[] parameters)
    {
        await using var command = database.DataSource.CreateCommand(sql);

        foreach (var parameter in parameters)
        {
            command.Parameters.Add(new NpgsqlParameter { Value = parameter });
        }

        await command.ExecuteNonQueryAsync();
    }

    private sealed record World(
        Guid Mine,
        Guid Theirs,
        Guid[] SharedFolders,
        Guid[] SharedDocuments,
        Guid ForeignOnlyFolder,
        Guid ForeignOnlyDocument
    );
}
