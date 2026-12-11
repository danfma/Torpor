using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Queries;
using Torpor.Testing.Publishing.Documents;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.Documents;

/// <summary>
/// JSON documents in <c>jsonb</c> columns (ADR-0027) against a real PostgreSQL through a plain slim
/// data source, with no <c>EnableDynamicJson</c> and no driver plugin: the document is serialized
/// only through System.Text.Json source-generated metadata and bound as <c>jsonb</c>. They check
/// the round trip with nested arrays, SQL NULL, the refusals, dirty checking of a document edited
/// in place (an untouched or reverted one writes nothing: the row's <c>xmin</c> proves it), a DTO
/// projection and a native SQL hole. A suite inherits them with <c>[InheritsTests]</c> and
/// supplies the database, so they run under JIT and Native AOT.
/// </summary>
public abstract class DocumentScenarios(ScenarioDatabase database)
{
    internal const string Ddl = """
        CREATE TABLE IF NOT EXISTS dossiers (
            id uuid PRIMARY KEY,
            title text NOT NULL,
            canvas jsonb NULL,
            draft jsonb NULL,
            bounds jsonb NULL,
            frame jsonb NULL
        );
        """;

    private static readonly ResultTransformer<DossierSummary> Summaries =
        Transformers.AliasToBean<DossierSummary>();

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ADocumentWithNestedArraysRoundTripsAsJsonb(SessionApi api)
    {
        var dossier = new Dossier(Guid.NewGuid(), "trip", SampleCanvas());

        await using (var session = Factory().OpenSession(TenantScope.Global))
        {
            session.Add(dossier);
            await session.Flush(api);
        }

        await using var reader = Factory().OpenSession(TenantScope.Global);
        var loaded = (await reader.Get<Dossier, Guid>(api, dossier.Id))!;

        await Assert.That(loaded.Canvas.Theme).IsEqualTo("dark");
        await Assert.That(loaded.Canvas.Sections.Count).IsEqualTo(2);
        await Assert.That(loaded.Canvas.Sections[0].Title).IsEqualTo("morning");
        await Assert.That(loaded.Canvas.Sections[0].Tiles.Count).IsEqualTo(2);
        await Assert
            .That(string.Join(",", loaded.Canvas.Sections[0].Tiles[1].Position))
            .IsEqualTo("3,4");
        await Assert.That(loaded.Canvas.Sections[1].Tiles).IsEmpty();

        // The column holds a real jsonb document, not text: the database can navigate it.
        await Assert
            .That(await ScalarAsync("jsonb_typeof(canvas)", dossier.Id))
            .IsEqualTo("object");
        await Assert
            .That(
                await ScalarAsync("canvas->'sections'->0->'tiles'->1->'position'->>1", dossier.Id)
            )
            .IsEqualTo("4");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task StructDocumentsAndTheirNullableRoundTrip(SessionApi api)
    {
        var dossier = new Dossier(Guid.NewGuid(), "frames", SampleCanvas());

        dossier.Resize(new Geometry(640, 480));
        dossier.Reframe(new Geometry(10, 20));

        await using (var session = Factory().OpenSession(TenantScope.Global))
        {
            session.Add(dossier);
            await session.Flush(api);
        }

        await using var reader = Factory().OpenSession(TenantScope.Global);
        var loaded = (await reader.Get<Dossier, Guid>(api, dossier.Id))!;

        await Assert.That(loaded.Bounds).IsEqualTo(new Geometry(640, 480));
        await Assert.That(loaded.Frame).IsEqualTo(new Geometry(10, 20));
        await Assert.That(await ScalarAsync("frame->>'width'", dossier.Id)).IsEqualTo("10");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnAbsentDocumentIsSqlNullAndComesBackNull(SessionApi api)
    {
        var dossier = new Dossier(Guid.NewGuid(), "absent", SampleCanvas());

        await using (var session = Factory().OpenSession(TenantScope.Global))
        {
            session.Add(dossier);
            await session.Flush(api);
        }

        await Assert.That(await ScalarAsync("draft IS NULL", dossier.Id)).IsEqualTo("true");
        await Assert.That(await ScalarAsync("frame IS NULL", dossier.Id)).IsEqualTo("true");

        await using var reader = Factory().OpenSession(TenantScope.Global);
        var loaded = (await reader.Get<Dossier, Guid>(api, dossier.Id))!;

        await Assert.That(loaded.Draft).IsNull();
        await Assert.That(loaded.Frame).IsNull();
    }

    /// <summary>SQL NULL in a non-nullable document, a class or a struct, is refused naming the column.</summary>
    [Test]
    [Arguments("canvas", SessionApi.Sync)]
    [Arguments("canvas", SessionApi.Async)]
    [Arguments("bounds", SessionApi.Sync)]
    [Arguments("bounds", SessionApi.Async)]
    public async Task ASqlNullInANonNullableDocumentIsRefusedNamingTheColumn(
        string column,
        SessionApi api
    )
    {
        var id = Guid.NewGuid();

        await ExecuteAsync(
            "INSERT INTO dossiers (id, title, canvas, bounds) VALUES ($1, 'broken', '{}', '{}')",
            id
        );

        await ExecuteAsync($"UPDATE dossiers SET {column} = NULL WHERE id = $1", id);

        await using var session = Factory().OpenSession(TenantScope.Global);

        await Assert
            .That(async () => await session.Get<Dossier, Guid>(api, id))
            .Throws<InvalidOperationException>()
            .WithMessageContaining(column)
            .And.HasMessageContaining("dossiers");
    }

    /// <summary>
    /// The JSON <c>null</c> is not SQL NULL: it is refused naming the column whatever the member,
    /// a class or a nullable class, a non-nullable struct (which System.Text.Json would refuse
    /// without naming it) or a nullable struct.
    /// </summary>
    [Test]
    [Arguments("canvas", SessionApi.Sync)]
    [Arguments("canvas", SessionApi.Async)]
    [Arguments("draft", SessionApi.Sync)]
    [Arguments("draft", SessionApi.Async)]
    [Arguments("bounds", SessionApi.Sync)]
    [Arguments("bounds", SessionApi.Async)]
    [Arguments("frame", SessionApi.Sync)]
    [Arguments("frame", SessionApi.Async)]
    public async Task TheJsonNullInADocumentColumnIsRefusedNamingTheColumn(
        string column,
        SessionApi api
    )
    {
        var id = Guid.NewGuid();

        await ExecuteAsync(
            "INSERT INTO dossiers (id, title, canvas, bounds) VALUES ($1, 'nulled', '{}', '{}')",
            id
        );

        await ExecuteAsync($"UPDATE dossiers SET {column} = 'null' WHERE id = $1", id);

        await using var session = Factory().OpenSession(TenantScope.Global);

        await Assert
            .That(async () => await session.Get<Dossier, Guid>(api, id))
            .Throws<InvalidOperationException>()
            .WithMessageContaining($"dossiers.{column}")
            .And.HasMessageContaining("JSON null");
    }

    /// <summary>
    /// <see cref="EntityRefresh.Full"/> copies the row's document over the tracked entity and
    /// recaptures its snapshot (ADR-0023, Amendment 2; ADR-0027, Decision 6): the in-place edit that
    /// was pending is gone, the refreshed document is clean (the flush writes nothing: the row's
    /// <c>xmin</c> proves it), and an edit made after the refresh is written.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFullRefreshTakesTheRowsDocumentAndRecapturesItsSnapshot(SessionApi api)
    {
        var id = await SeedAsync(api);

        await using var session = Factory().OpenSession(TenantScope.Global);
        session.FlushMode = FlushMode.Manual;

        var loaded = (await session.Get<Dossier, Guid>(api, id))!;
        var held = loaded.Canvas;

        held.Theme = "pending";

        var replacement = new Canvas { Theme = "native" };

        var returned = await session
            .CreateSQLQuery(
                $"UPDATE dossiers SET canvas = {replacement} WHERE id = {id} RETURNING *"
            )
            .AddEntity<Dossier>(EntityRefresh.Full)
            .UniqueResult(api);

        await Assert.That(returned).IsSameReferenceAs(loaded);
        await Assert.That(loaded.Canvas).IsNotSameReferenceAs(held);
        await Assert.That(loaded.Canvas.Theme).IsEqualTo("native");

        var refreshed = await ScalarAsync("xmin::text", id);

        await session.Flush(api);

        await Assert.That(await ScalarAsync("xmin::text", id)).IsEqualTo(refreshed);

        loaded.Canvas.Theme = "after";

        await session.Flush(api);

        await Assert.That(await ScalarAsync("canvas->>'theme'", id)).IsEqualTo("after");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnEditInsideALoadedDocumentIsDetectedAndWritten(SessionApi api)
    {
        var id = await SeedAsync(api);

        await using (var session = Factory().OpenSession(TenantScope.Global))
        {
            var dossier = (await session.Get<Dossier, Guid>(api, id))!;

            dossier.Canvas.Theme = "contrast";
            dossier.Canvas.Sections[0].Tiles.Add(new Tile { Name = "added", Position = [9, 9] });

            await session.Flush(api);
        }

        await Assert.That(await ScalarAsync("canvas->>'theme'", id)).IsEqualTo("contrast");
        await Assert
            .That(await ScalarAsync("jsonb_array_length(canvas->'sections'->0->'tiles')", id))
            .IsEqualTo("3");

        await using var reader = Factory().OpenSession(TenantScope.Global);
        var loaded = (await reader.Get<Dossier, Guid>(api, id))!;

        await Assert.That(loaded.Canvas.Sections[0].Tiles[2].Name).IsEqualTo("added");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ADocumentThatIsNotTouchedWritesNothing(SessionApi api)
    {
        var id = await SeedAsync(api);
        var before = await ScalarAsync("xmin::text", id);

        await using (var session = Factory().OpenSession(TenantScope.Global))
        {
            var dossier = (await session.Get<Dossier, Guid>(api, id))!;

            // Reading the document is not changing it.
            await Assert.That(dossier.Canvas.Sections.Count).IsEqualTo(2);

            await session.Flush(api);
            await session.Flush(api);
        }

        await Assert.That(await ScalarAsync("xmin::text", id)).IsEqualTo(before);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnEditThatIsRevertedBeforeTheFlushWritesNothing(SessionApi api)
    {
        var id = await SeedAsync(api);
        var before = await ScalarAsync("xmin::text", id);

        await using (var session = Factory().OpenSession(TenantScope.Global))
        {
            var dossier = (await session.Get<Dossier, Guid>(api, id))!;

            dossier.Canvas.Theme = "contrast";
            dossier.Canvas.Theme = "dark";

            await session.Flush(api);
        }

        await Assert.That(await ScalarAsync("xmin::text", id)).IsEqualTo(before);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ReplacingOrClearingADocumentIsWritten(SessionApi api)
    {
        var id = await SeedAsync(api);

        await using (var session = Factory().OpenSession(TenantScope.Global))
        {
            var dossier = (await session.Get<Dossier, Guid>(api, id))!;

            dossier.WriteDraft(new Canvas { Theme = "draft" });
            dossier.Resize(new Geometry(1, 2));
            dossier.Reframe(new Geometry(3, 4));
            dossier.ReplaceCanvas(new Canvas { Theme = "replaced" });

            await session.Flush(api);
        }

        await using (var session = Factory().OpenSession(TenantScope.Global))
        {
            var dossier = (await session.Get<Dossier, Guid>(api, id))!;

            await Assert.That(dossier.Draft!.Theme).IsEqualTo("draft");
            await Assert.That(dossier.Bounds).IsEqualTo(new Geometry(1, 2));
            await Assert.That(dossier.Frame).IsEqualTo(new Geometry(3, 4));
            await Assert.That(dossier.Canvas.Theme).IsEqualTo("replaced");

            dossier.WriteDraft(null);
            dossier.Reframe(null);

            await session.Flush(api);
        }

        await Assert.That(await ScalarAsync("draft IS NULL", id)).IsEqualTo("true");
        await Assert.That(await ScalarAsync("frame IS NULL", id)).IsEqualTo("true");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ADtoProjectionReadsJsonbColumns(SessionApi api)
    {
        var id = await SeedAsync(api);

        await ExecuteAsync(
            "UPDATE dossiers SET frame = '{\"width\":7,\"height\":8}' WHERE id = $1",
            id
        );

        await using var session = Factory().OpenSession(TenantScope.Global);

        var summaries = await session
            .CreateSQLQuery($"SELECT id, title, canvas, frame FROM dossiers WHERE id = {id}")
            .SetResultTransformer(Summaries)
            .List(api);

        var summary = summaries.Single();

        await Assert.That(summary.Title).IsEqualTo("seeded");
        await Assert.That(summary.Canvas.Theme).IsEqualTo("dark");
        await Assert.That(summary.Canvas.Sections.Count).IsEqualTo(2);
        await Assert.That(summary.Frame).IsEqualTo(new Geometry(7, 8));
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANativeSqlHoleBindsADocumentAsJsonb(SessionApi api)
    {
        var id = await SeedAsync(api);

        await using var session = Factory().OpenSession(TenantScope.Global);

        // The jsonb containment operator exists only when the hole is a jsonb parameter, not text.
        var containing = new Canvas { Theme = "dark" };
        var other = new Canvas { Theme = "neon" };

        var matches = await session
            .CreateSQLQuery(
                $"SELECT count(*) FROM dossiers WHERE id = {id} AND canvas @> {containing}"
            )
            .UniqueResult<long>(api);

        var misses = await session
            .CreateSQLQuery($"SELECT count(*) FROM dossiers WHERE id = {id} AND canvas @> {other}")
            .UniqueResult<long>(api);

        await Assert.That(matches).IsEqualTo(1L);
        await Assert.That(misses).IsEqualTo(0L);
    }

    private static Canvas SampleCanvas() =>
        new()
        {
            Theme = "dark",
            Sections =
            [
                new Section
                {
                    Title = "morning",
                    Tiles =
                    [
                        new Tile { Name = "clock", Position = [0, 1] },
                        new Tile { Name = "weather", Position = [3, 4] },
                    ],
                },
                new Section { Title = "evening", Tiles = [] },
            ],
        };

    /// <summary>
    /// The registry the generator emitted for this assembly, so the scenarios use the document
    /// registrations it wrote. It holds the tenant-scoped scenario mappings too, hence the global scope.
    /// </summary>
    private SessionFactory Factory() =>
        SessionFactory.Create(NpgsqlProvider.Create(database.DataSource), TorporMappings.AddTo);

    private async Task<Guid> SeedAsync(SessionApi api)
    {
        var dossier = new Dossier(Guid.NewGuid(), "seeded", SampleCanvas());

        await using var session = Factory().OpenSession(TenantScope.Global);

        session.Add(dossier);
        await session.Flush(api);

        return dossier.Id;
    }

    private async Task ExecuteAsync(string sql, Guid id)
    {
        await using var command = database.DataSource.CreateCommand(sql);

        command.Parameters.Add(new NpgsqlParameter { Value = id });

        await command.ExecuteNonQueryAsync();
    }

    /// <summary>One expression of the dossier's row, as the database prints it.</summary>
    private async Task<string?> ScalarAsync(string expression, Guid id)
    {
        await using var command = database.DataSource.CreateCommand(
            $"SELECT ({expression})::text FROM dossiers WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter { Value = id });

        var value = await command.ExecuteScalarAsync();

        return Convert.ToString(value, CultureInfo.InvariantCulture);
    }
}
