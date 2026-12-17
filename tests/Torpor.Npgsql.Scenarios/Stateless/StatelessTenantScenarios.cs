using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.Tenancy;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Testing.Publishing.Tenancy;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.Stateless;

/// <summary>
/// A tenant-scoped import through a stateless session (ADR-0033, Decisions 2 and 4; ADR-0013)
/// against a real PostgreSQL. Two tenants hold rows with the same identifiers (the tables key on
/// tenant and identifier), and a session opened for one of them imports, updates and deletes its own
/// rows while the other tenant's stay invisible and untouched; whatever claims another tenant is
/// refused before any statement is sent. The tables are those of the tenancy scenarios. A suite
/// inherits them with <c>[InheritsTests]</c> and supplies the database, so they run under JIT and
/// Native AOT. Every scenario draws its own two tenants, so they run in parallel on one database.
/// </summary>
public abstract class StatelessTenantScenarios(ScenarioDatabase database)
{
    private const int Rows = 3;

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnImportFillsTheSessionsTenantAndNeverTouchesTheRowsOfTheOtherTenant(
        SessionApi api
    )
    {
        var world = await SeedForeignTenantAsync();
        var folders = NewFolders(world.Shared, "mine");
        var documents = NewDocuments(folders);

        await using (
            var session = Factory().OpenStatelessSession(TenantIdentifier.From(world.Mine))
        )
        {
            // The foreign key makes the order the job's: folders, then the documents that name them.
            await session.InsertMultiple(api, folders);
            await session.InsertMultiple(api, documents);

            await Assert.That(folders.All(folder => folder.Tenant == world.Mine)).IsTrue();
            await Assert.That(documents.All(document => document.Tenant == world.Mine)).IsTrue();

            await Assert.That(await CountAsync("tenant_folders", world.Mine)).IsEqualTo(Rows);
            await Assert.That(await CountAsync("tenant_documents", world.Mine)).IsEqualTo(Rows);

            foreach (var folder in folders)
            {
                folder.Retitle("mine, retitled");
            }

            foreach (var document in documents)
            {
                document.Retitle("mine, retitled");
            }

            await session.UpdateMultiple(api, folders);
            await session.UpdateMultiple(api, documents);

            await Assert.That(folders.All(folder => folder.Version == 1)).IsTrue();

            foreach (var document in documents)
            {
                await Assert
                    .That(await TitleAsync("tenant_documents", document.Id, world.Mine))
                    .IsEqualTo("mine, retitled");
            }

            foreach (var folder in folders)
            {
                await Assert
                    .That(await TitleAsync("tenant_folders", folder.Id, world.Mine))
                    .IsEqualTo("mine, retitled");
            }

            await session.DeleteMultiple(api, documents.Take(1).ToList());

            await Assert.That(await CountAsync("tenant_documents", world.Mine)).IsEqualTo(Rows - 1);
        }

        await AssertTheForeignTenantIsUntouchedAsync(world);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnInstanceOfAnotherTenantRefusesTheWholeCallBeforeAnyStatementAndFillsNothing(
        SessionApi api
    )
    {
        var world = await SeedForeignTenantAsync();
        var mine = NewFolders(world.Shared, "mine");
        var foreign = new TenantFolder(Guid.NewGuid(), "foreign", world.Theirs);

        await using var session = Factory().OpenStatelessSession(TenantIdentifier.From(world.Mine));

        await Assert
            .That(async () =>
                await session.InsertMultiple(api, new List<TenantFolder>(mine) { foreign })
            )
            .Throws<TenantMismatchException>();

        // The refusal came before the send and before the fill: nothing was written, and the
        // instances that had no tenant still have none.
        await Assert.That(await CountAsync("tenant_folders", world.Mine)).IsEqualTo(0);
        await Assert.That(mine.All(folder => folder.Tenant == Guid.Empty)).IsTrue();
        await Assert.That(foreign.Tenant).IsEqualTo(world.Theirs);
        await Assert.That(session.State).IsEqualTo(SessionState.Open);

        // The same session still imports what is its own.
        await session.InsertMultiple(api, mine);

        await Assert.That(await CountAsync("tenant_folders", world.Mine)).IsEqualTo(Rows);

        await AssertTheForeignTenantIsUntouchedAsync(world);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUpdateOrDeleteThatNamesTheOtherTenantsRowsByIdentifierIsStaleAndChangesNothing(
        SessionApi api
    )
    {
        var world = await SeedForeignTenantAsync();
        var folders = NewFolders(world.Shared, "mine");
        var documents = NewDocuments(folders);

        await using var session = Factory().OpenStatelessSession(TenantIdentifier.From(world.Mine));

        await session.InsertMultiple(api, folders);
        await session.InsertMultiple(api, documents);

        // These rows exist only for the other tenant. An instance that carries no tenant takes the
        // session's, and the folder even carries the version the row has, so the statement is
        // qualified by the tenant and it alone keeps the row out of reach.
        var strangerFolders = world
            .OnlyTheirs.Select(id => new TenantFolder(id, "hijacked"))
            .ToList();
        var strangerDocuments = world
            .OnlyTheirs.Select(id => new TenantDocument(id, "hijacked"))
            .ToList();

        await Assert
            .That(async () => await session.UpdateMultiple(api, strangerFolders))
            .Throws<StaleObjectStateException>();

        await Assert
            .That(async () => await session.DeleteMultiple(api, strangerDocuments))
            .Throws<StaleObjectStateException>();

        await Assert.That(session.State).IsEqualTo(SessionState.Open);

        // A call that mixes the session's own rows with the other tenant's is undone as a whole.
        var mixed = new List<TenantDocument> { documents[0], strangerDocuments[0], documents[1] };

        await Assert
            .That(async () => await session.DeleteMultiple(api, mixed))
            .Throws<StaleObjectStateException>();

        await Assert.That(await CountAsync("tenant_documents", world.Mine)).IsEqualTo(Rows);

        await AssertTheForeignTenantIsUntouchedAsync(world);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ASingleWriteOfAnotherTenantsInstanceIsRefusedAndTheSessionStaysOpen(
        SessionApi api
    )
    {
        var world = await SeedForeignTenantAsync();
        var foreign = new TenantFolder(world.Shared[0], "foreign", world.Theirs);

        await using var session = Factory().OpenStatelessSession(TenantIdentifier.From(world.Mine));

        await Assert
            .That(async () => await session.Insert(api, foreign))
            .Throws<TenantMismatchException>();
        await Assert
            .That(async () => await session.Update(api, foreign))
            .Throws<TenantMismatchException>();
        await Assert
            .That(async () => await session.Delete(api, foreign))
            .Throws<TenantMismatchException>();

        await Assert.That(session.State).IsEqualTo(SessionState.Open);

        await AssertTheForeignTenantIsUntouchedAsync(world);
    }

    private static Guid[] NewIds() =>
        Enumerable.Range(0, Rows).Select(_ => Guid.NewGuid()).ToArray();

    private static List<TenantFolder> NewFolders(IEnumerable<Guid> ids, string title) =>
        ids.Select(id => new TenantFolder(id, title)).ToList();

    private static List<TenantDocument> NewDocuments(List<TenantFolder> folders) =>
        folders
            .Select(folder =>
            {
                var document = new TenantDocument(folder.Id, $"{folder.Title} document");

                document.PlaceIn(folder);

                return document;
            })
            .ToList();

    private SessionFactory Factory() =>
        SessionFactory.Create(NpgsqlProvider.Create(database.DataSource), catalog =>
        {
            catalog.Add<TenantFolderPersistence, TenantFolder, Guid, TenantFolderSnapshot>();
            catalog.Add<TenantDocumentPersistence, TenantDocument, Guid, TenantDocumentSnapshot>();
        });

    /// <summary>
    /// Another tenant's folders and documents: some whose very identifiers a session of <c>Mine</c>
    /// will use too (the tables key on tenant and identifier), and some only that tenant has.
    /// </summary>
    private async Task<World> SeedForeignTenantAsync()
    {
        // A document shares the identifier of its folder, so one list names both.
        var world = new World(Guid.NewGuid(), Guid.NewGuid(), NewIds(), NewIds());

        foreach (var id in world.Shared.Concat(world.OnlyTheirs))
        {
            await ExecuteAsync(
                "INSERT INTO tenant_folders VALUES ($1, $2, $3, 0)",
                id,
                world.Theirs,
                "theirs"
            );

            await ExecuteAsync(
                "INSERT INTO tenant_documents VALUES ($1, $2, $3, $4)",
                id,
                world.Theirs,
                "theirs document",
                id
            );
        }

        return world;
    }

    private async Task AssertTheForeignTenantIsUntouchedAsync(World world)
    {
        await Assert.That(await CountAsync("tenant_folders", world.Theirs)).IsEqualTo(Rows * 2);
        await Assert.That(await CountAsync("tenant_documents", world.Theirs)).IsEqualTo(Rows * 2);

        foreach (var id in world.Shared.Concat(world.OnlyTheirs))
        {
            await Assert
                .That(await TitleAsync("tenant_folders", id, world.Theirs))
                .IsEqualTo("theirs");
            await Assert
                .That(await TitleAsync("tenant_documents", id, world.Theirs))
                .IsEqualTo("theirs document");
            await Assert.That(await VersionAsync(id, world.Theirs)).IsEqualTo(0);
        }
    }

    private async Task ExecuteAsync(string sql, params object[] parameters)
    {
        await using var command = database.DataSource.CreateCommand(sql);

        foreach (var parameter in parameters)
        {
            command.Parameters.Add(new NpgsqlParameter { Value = parameter });
        }

        await command.ExecuteNonQueryAsync();
    }

    private async Task<long> CountAsync(string table, Guid tenant)
    {
        await using var command = database.DataSource.CreateCommand(
            $"SELECT count(*) FROM {table} WHERE tenant_id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = tenant });

        return (long)(await command.ExecuteScalarAsync())!;
    }

    private async Task<string?> TitleAsync(string table, Guid id, Guid tenant)
    {
        await using var command = database.DataSource.CreateCommand(
            $"SELECT title FROM {table} WHERE id = $1 AND tenant_id = $2"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });
        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = tenant });

        return await command.ExecuteScalarAsync() as string;
    }

    private async Task<int> VersionAsync(Guid id, Guid tenant)
    {
        await using var command = database.DataSource.CreateCommand(
            "SELECT version FROM tenant_folders WHERE id = $1 AND tenant_id = $2"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });
        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = tenant });

        return (int)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>The two tenants of a scenario and the identifiers of the other tenant's folders and documents, shared with the session's tenant or not.</summary>
    private sealed record World(Guid Mine, Guid Theirs, Guid[] Shared, Guid[] OnlyTheirs);
}
