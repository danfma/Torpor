using System;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql;
using Torpor.Sql.Schema;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.Inheritance.Mapped;

/// <summary>
/// Live PostgreSQL scenarios for ADR-0034 table-per-hierarchy inheritance with the persistence the
/// generator emits, registered by the generated <c>TorporMappings.AddTo</c> (Native AOT clean).
/// A suite inherits these tests with <c>[InheritsTests]</c> and supplies the database.
/// </summary>
public abstract class TphGeneratedScenarios(ScenarioDatabase database)
{
    private const string AssetRow = """
        SELECT asset_kind, version::text, name, cost::text, serial, laptop_code, width::text,
            height::text, rating::text, server_code, role, spec ->> 'Cores', salvage::text,
            seats::text
        FROM tph_gen.assets
        WHERE id = $1
        """;

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task InsertsEveryTypeAndReadsItBackByRootAndSubtype(SessionApi api)
    {
        await using var dataSource = await GeneratedHierarchyDatabase.OpenAsync(database);
        var factory = Factory(dataSource);
        var fleet = await SeedAsync(factory, api);

        await Assert
            .That(await RowAsync(dataSource, fleet.Laptop))
            .IsEqualTo("laptop|1|work|1500.00|SN-L-1|L-1|35|NULL|NULL|NULL|NULL|NULL|NULL|NULL");

        await Assert
            .That(await RowAsync(dataSource, fleet.Rugged))
            .IsEqualTo("rugged|1|field|1500.00|SN-R-1|R-1|40|5|8|NULL|NULL|NULL|NULL|NULL");

        await Assert
            .That(await RowAsync(dataSource, fleet.Server))
            .IsEqualTo(
                "server|1|build|9000.00|SN-S-1|NULL|NULL|NULL|NULL|S-1|web_server|32|NULL|NULL"
            );

        await Assert
            .That(await RowAsync(dataSource, fleet.License))
            .IsEqualTo("license|1|ide|250.00|NULL|NULL|NULL|NULL|NULL|NULL|NULL|NULL|NULL|10");

        await using var session = factory.OpenSession(TenantScope.Global);

        var rugged = await session.Get<Asset, Guid>(api, fleet.Rugged) as RuggedLaptop;

        await Assert.That(rugged).IsNotNull();
        await Assert.That(rugged!.Name).IsEqualTo("field");
        await Assert.That(rugged.Cost).IsEqualTo(new AssetCost(1500.00m));
        await Assert.That(rugged.Serial).IsEqualTo("SN-R-1");
        await Assert.That(rugged.Code).IsEqualTo("R-1");
        await Assert.That(rugged.Size).IsEqualTo(new Dimensions(40, 5));
        await Assert.That(rugged.Rating).IsEqualTo(8);

        await Assert
            .That(ReferenceEquals(rugged, await session.Get<Laptop, Guid>(api, fleet.Rugged)))
            .IsTrue();

        await Assert
            .That(ReferenceEquals(rugged, await session.Get<Equipment, Guid>(api, fleet.Rugged)))
            .IsTrue();

        var server = await session.Get<Server, Guid>(api, fleet.Server);

        await Assert.That(server).IsNotNull();
        await Assert.That(server!.Code).IsEqualTo("S-1");
        await Assert.That(server.Role).IsEqualTo(AssetRole.WebServer);
        await Assert.That(server.Spec).IsEqualTo(new AssetSpec("acme", 32));
        await Assert.That(server.Salvage).IsNull();

        await Assert
            .That(ReferenceEquals(server, await session.Get<Asset, Guid>(api, fleet.Server)))
            .IsTrue();

        var license = await session.Get<SoftwareLicense, Guid>(api, fleet.License);

        await Assert.That(license!.Seats).IsEqualTo(10);
        await Assert.That(await session.Get<Asset, Guid>(api, Guid.NewGuid())).IsNull();
        await Assert.That(await session.Get<Server, Guid>(api, Guid.NewGuid())).IsNull();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task UpdatesSubtypeColumnsOnlyWhenTheyChangedAndDeletes(SessionApi api)
    {
        await using var dataSource = await GeneratedHierarchyDatabase.OpenAsync(database);
        var factory = Factory(dataSource);
        var fleet = await SeedAsync(factory, api);

        await using (var session = factory.OpenSession(TenantScope.Global))
        {
            var laptop = await session.Get<Laptop, Guid>(api, fleet.Laptop);
            var rugged = await session.Get<RuggedLaptop, Guid>(api, fleet.Rugged);
            var server = await session.Get<Server, Guid>(api, fleet.Server);
            var license = await session.Get<SoftwareLicense, Guid>(api, fleet.License);

            laptop!.Size = new Dimensions(36, 2);
            rugged!.Rating = 9;
            server!.Code = "S-2";
            server.Role = AssetRole.DatabaseServer;
            server.Spec = new AssetSpec("acme", 64);
            server.Salvage = new AssetCost(100.50m);
            server.Cost = new AssetCost(8000.00m);
            license!.Seats = null;
            await session.Flush(api);

            // Nothing changed since: a snapshot that lost a value would write the rows again.
            await session.Flush(api);
        }

        await Assert
            .That(await RowAsync(dataSource, fleet.Laptop))
            .IsEqualTo("laptop|2|work|1500.00|SN-L-1|L-1|36|2|NULL|NULL|NULL|NULL|NULL|NULL");

        await Assert
            .That(await RowAsync(dataSource, fleet.Rugged))
            .IsEqualTo("rugged|2|field|1500.00|SN-R-1|R-1|40|5|9|NULL|NULL|NULL|NULL|NULL");

        await Assert
            .That(await RowAsync(dataSource, fleet.Server))
            .IsEqualTo(
                "server|2|build|8000.00|SN-S-1|NULL|NULL|NULL|NULL|S-2|database_server|64|100.50|NULL"
            );

        await Assert
            .That(await RowAsync(dataSource, fleet.License))
            .IsEqualTo("license|2|ide|250.00|NULL|NULL|NULL|NULL|NULL|NULL|NULL|NULL|NULL|NULL");

        await using (var session = factory.OpenSession(TenantScope.Global))
        {
            session.Delete((await session.Get<Asset, Guid>(api, fleet.Rugged))!);
            session.Delete((await session.Get<Server, Guid>(api, fleet.Server))!);
            await session.Flush(api);
        }

        await Assert.That(await RowAsync(dataSource, fleet.Rugged)).IsEqualTo("");
        await Assert.That(await RowAsync(dataSource, fleet.Server)).IsEqualTo("");
        await Assert.That(await RowAsync(dataSource, fleet.Laptop)).IsNotEqualTo("");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task RefusesARowOfAnotherTypeColdAndWarm(SessionApi api)
    {
        await using var dataSource = await GeneratedHierarchyDatabase.OpenAsync(database);
        var factory = Factory(dataSource);
        var fleet = await SeedAsync(factory, api);

        await using (var cold = factory.OpenSession(TenantScope.Global))
        {
            var failure = await Assert
                .That(async () => await cold.Get<Server, Guid>(api, fleet.Laptop))
                .Throws<WrongClassException>();

            await Assert.That(failure!.RootType).IsEqualTo(typeof(Asset));
            await Assert.That(failure.ExpectedType).IsEqualTo(typeof(Server));
            await Assert.That(failure.Identifier).IsEqualTo(fleet.Laptop);
        }

        await using (var cold = factory.OpenSession(TenantScope.Global))
        {
            await Assert
                .That(async () => await cold.Get<RuggedLaptop, Guid>(api, fleet.Laptop))
                .Throws<WrongClassException>();
        }

        await using var warm = factory.OpenSession(TenantScope.Global);

        var laptop = await warm.Get<Laptop, Guid>(api, fleet.Laptop);

        await Assert
            .That(async () => await warm.Get<Server, Guid>(api, fleet.Laptop))
            .Throws<WrongClassException>();

        await Assert
            .That(async () => await warm.Get<RuggedLaptop, Guid>(api, fleet.Laptop))
            .Throws<WrongClassException>();

        await Assert
            .That(ReferenceEquals(laptop, await warm.Get<Asset, Guid>(api, fleet.Laptop)))
            .IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task RefreshReadsSubtypeColumnsAndRefusesAChangedDiscriminator(SessionApi api)
    {
        await using var dataSource = await GeneratedHierarchyDatabase.OpenAsync(database);
        var factory = Factory(dataSource);
        var fleet = await SeedAsync(factory, api);

        await using var session = factory.OpenSession(TenantScope.Global);

        var server = await session.Get<Server, Guid>(api, fleet.Server);

        await GeneratedHierarchyDatabase.ExecuteAsync(
            dataSource,
            $"UPDATE tph_gen.assets SET server_code = 'S-9', role = 'database_server', salvage = 7 WHERE id = '{fleet.Server}'"
        );

        await RefreshAsync(session, api, fleet.Server);

        await Assert.That(server!.Code).IsEqualTo("S-9");
        await Assert.That(server.Role).IsEqualTo(AssetRole.DatabaseServer);
        await Assert.That(server.Salvage).IsEqualTo(new AssetCost(7m));

        await GeneratedHierarchyDatabase.ExecuteAsync(
            dataSource,
            $"UPDATE tph_gen.assets SET asset_kind = 'license', server_code = 'S-10' WHERE id = '{fleet.Server}'"
        );

        await Assert
            .That(async () => await RefreshAsync(session, api, fleet.Server))
            .Throws<WrongClassException>();

        await Assert.That(server.Code).IsEqualTo("S-9");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task RefusesAClassNoMappingCovers(SessionApi api)
    {
        await using var dataSource = await GeneratedHierarchyDatabase.OpenAsync(database);
        var factory = Factory(dataSource);

        await using var session = factory.OpenSession(TenantScope.Global);

        var unmapped = new UnmappedLaptop(Guid.NewGuid());

        await Assert.That(() => session.Add<Laptop>(unmapped)).Throws<InvalidOperationException>();
        await Assert.That(() => session.Add<Asset>(unmapped)).Throws<InvalidOperationException>();

        await session.Flush(api);

        await Assert.That(await RowAsync(dataSource, unmapped.Id)).IsEqualTo("");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task QueriesTheRootByItsOwnColumns(SessionApi api)
    {
        await using var dataSource = await GeneratedHierarchyDatabase.OpenAsync(database);
        var factory = Factory(dataSource);
        var fleet = await SeedAsync(factory, api);

        await using var session = factory.OpenSession(TenantScope.Global);

        var query = session
            .Query<Asset>()
            .Where(AssetColumns.Id.In(fleet.Laptop, fleet.Server, fleet.License));

        var assets = api == SessionApi.Sync ? query.List() : await query.ListAsync();

        await Assert
            .That(api == SessionApi.Sync ? query.Count() : await query.CountAsync())
            .IsEqualTo(3L);

        await Assert.That(() => session.Query<Laptop>()).Throws<NotSupportedException>();
        await Assert.That(assets.Count).IsEqualTo(3);
        await Assert.That(assets.Single(asset => asset.Id == fleet.Laptop) is Laptop).IsTrue();
        await Assert.That(assets.Single(asset => asset.Id == fleet.Server) is Server).IsTrue();

        await Assert
            .That(assets.Single(asset => asset.Id == fleet.License) is SoftwareLicense)
            .IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ScopesAHierarchyToItsTenantAndGuardsItByRowVersion(SessionApi api)
    {
        await using var dataSource = await GeneratedHierarchyDatabase.OpenAsync(database);
        var factory = Factory(dataSource);
        var owner = TenantIdentifier.From(Guid.NewGuid());
        var other = TenantIdentifier.From(Guid.NewGuid());
        var standardId = Guid.NewGuid();
        var escalatedId = Guid.NewGuid();

        await using (var write = factory.OpenSession(owner))
        {
            write.Add(new WorkTicket(standardId, "standard"));
            write.Add(new EscalatedTicket(escalatedId, "escalated", 2));
            await write.Flush(api);
        }

        await using (var foreign = factory.OpenSession(other))
        {
            await Assert.That(await foreign.Get<WorkTicket, Guid>(api, escalatedId)).IsNull();
            await Assert.That(await foreign.Get<EscalatedTicket, Guid>(api, standardId)).IsNull();
        }

        await using var first = factory.OpenSession(owner);
        await using var second = factory.OpenSession(owner);

        var winner = (EscalatedTicket)(await first.Get<WorkTicket, Guid>(api, escalatedId))!;
        var loser = await second.Get<EscalatedTicket, Guid>(api, escalatedId);
        var standard = await first.Get<WorkTicket, Guid>(api, standardId);

        await Assert.That(standard!.GetType()).IsEqualTo(typeof(WorkTicket));
        await Assert.That(winner.TenantId).IsEqualTo(owner.Value);
        await Assert.That(winner.Level).IsEqualTo(2);

        var loaded = winner.RowVersion;

        winner.Level = 3;
        await first.Flush(api);

        await Assert.That(winner.RowVersion).IsNotEqualTo(loaded);

        winner.Title = "again";
        await first.Flush(api);

        loser!.Level = 4;

        await Assert.That(async () => await second.Flush(api)).Throws<StaleObjectStateException>();

        first.Delete<WorkTicket>(winner);
        await first.Flush(api);

        await using var after = factory.OpenSession(owner);

        await Assert.That(await after.Get<WorkTicket, Guid>(api, escalatedId)).IsNull();
        await Assert.That(await after.Get<WorkTicket, Guid>(api, standardId)).IsNotNull();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task RoundTripsIntegerCharacterAndEnumDiscriminators(SessionApi api)
    {
        await using var dataSource = await GeneratedHierarchyDatabase.OpenAsync(database);
        var factory = Factory(dataSource);
        var meterId = Guid.NewGuid();
        var passId = Guid.NewGuid();
        var vipId = Guid.NewGuid();
        var circleId = Guid.NewGuid();
        var leadId = Guid.NewGuid();

        await using (var write = factory.OpenSession(TenantScope.Global))
        {
            write.Add<Meter>(new FlowMeter(meterId, 1.25m));
            write.Add(new EntryPass(passId));
            write.Add<EntryPass>(new VipPass(vipId, "north"));
            write.Add<Figure>(new Circle(circleId, 2.5));
            write.Add<Worker>(new Lead(leadId, "core"));
            await write.Flush(api);
        }

        await using (var session = factory.OpenSession(TenantScope.Global))
        {
            var meter = await session.Get<Meter, Guid>(api, meterId) as FlowMeter;
            var pass = await session.Get<EntryPass, Guid>(api, passId);
            var vip = await session.Get<EntryPass, Guid>(api, vipId) as VipPass;
            var circle = await session.Get<Figure, Guid>(api, circleId) as Circle;
            var lead = await session.Get<Worker, Guid>(api, leadId) as Lead;

            await Assert.That(meter!.Rate).IsEqualTo(1.25m);
            await Assert.That(pass!.GetType()).IsEqualTo(typeof(EntryPass));
            await Assert.That(vip!.Lounge).IsEqualTo("north");
            await Assert.That(circle!.Radius).IsEqualTo(2.5);
            await Assert.That(lead!.Team).IsEqualTo("core");

            // Meter is mapped immutable: its change is not written.
            meter.Rate = 9m;
            vip.Lounge = "south";
            circle.Radius = 3.5;
            lead.Team = "edge";
            await session.Flush(api);
        }

        await Assert
            .That(await KindRowAsync(dataSource, "meters", "kind", "rate", meterId))
            .IsEqualTo("7|1.25");

        await Assert
            .That(await KindRowAsync(dataSource, "entry_passes", "kind", "lounge", vipId))
            .IsEqualTo("v|south");

        await Assert
            .That(await KindRowAsync(dataSource, "figures", "shape", "radius", circleId))
            .IsEqualTo("3|3.5");

        await Assert
            .That(await KindRowAsync(dataSource, "workers", "grade", "team", leadId))
            .IsEqualTo("team_lead|edge");
    }

    [Test]
    public async Task ValidatesTheGeneratedColumnDefinitions()
    {
        await using var dataSource = await GeneratedHierarchyDatabase.OpenAsync(database);

        var factory = SessionFactory.Create(
            NpgsqlProvider.Create(dataSource),
            GeneratedHierarchyCatalog.AddTo
        );

        await factory.ValidateSchemaAsync();

        await GeneratedHierarchyDatabase.ExecuteAsync(
            dataSource,
            """
            DROP SCHEMA IF EXISTS tph_gen_sv CASCADE;
            CREATE SCHEMA tph_gen_sv;
            CREATE TABLE tph_gen_sv.devices (
                id uuid PRIMARY KEY,
                kind text NOT NULL,
                name text NULL,
                number text NOT NULL
            );
            """
        );

        try
        {
            var mismatched = SessionFactory.Create(
                NpgsqlProvider.Create(dataSource),
                static catalog =>
                {
                    catalog.Add<DevicePersistence, Device, Guid, DeviceSnapshot>();
                    catalog.AddSubclass<Device, Phone>();
                }
            );

            var failure = await Assert
                .That(() => mismatched.ValidateSchemaAsync())
                .Throws<SchemaValidationException>();

            await Assert
                .That(
                    string.Join(
                        ',',
                        failure!
                            .Mismatches.Select(mismatch => $"{mismatch.Column}:{mismatch.Kind}")
                            .Order()
                    )
                )
                .IsEqualTo(
                    $"name:{SchemaMismatchKind.ColumnAllowsNull},number:{SchemaMismatchKind.ColumnRejectsNull}"
                );
        }
        finally
        {
            await GeneratedHierarchyDatabase.ExecuteAsync(
                dataSource,
                "DROP SCHEMA IF EXISTS tph_gen_sv CASCADE"
            );
        }
    }

    private static SessionFactory Factory(NpgsqlDataSource dataSource) =>
        SessionFactory.Create(NpgsqlProvider.Create(dataSource), TorporMappings.AddTo);

    private static Task<string> RowAsync(NpgsqlDataSource dataSource, Guid id) =>
        GeneratedHierarchyDatabase.RowAsync(dataSource, AssetRow, id);

    private static Task<string> KindRowAsync(
        NpgsqlDataSource dataSource,
        string table,
        string discriminator,
        string column,
        Guid id
    ) =>
        GeneratedHierarchyDatabase.RowAsync(
            dataSource,
            $"SELECT {discriminator}::text, {column}::text FROM tph_gen.{table} WHERE id = $1",
            id
        );

    private static async Task RefreshAsync(ISession session, SessionApi api, Guid id)
    {
        var query = session
            .CreateSQLQuery(
                $"SELECT id, version, asset_kind, name, cost, serial, laptop_code, width, height, rating, server_code, role, spec, salvage, seats FROM tph_gen.assets WHERE id = {id}"
            )
            .AddEntity<Asset>(EntityRefresh.Full);

        _ = api == SessionApi.Sync ? query.List() : await query.ListAsync();
    }

    private static async Task<Fleet> SeedAsync(SessionFactory factory, SessionApi api)
    {
        var fleet = new Fleet(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        await using var session = factory.OpenSession(TenantScope.Global);

        session.Add(new Laptop(fleet.Laptop, "work", "L-1", new Dimensions(35, null)));
        session.Add<Asset>(new RuggedLaptop(fleet.Rugged, "field", "R-1", 8));

        session.Add(
            new Server(fleet.Server, "build", "S-1", AssetRole.WebServer, new AssetSpec("acme", 32))
        );

        session.Add(new SoftwareLicense(fleet.License, "ide", 10));
        await session.Flush(api);

        return fleet;
    }

    private sealed record Fleet(Guid Laptop, Guid Rugged, Guid Server, Guid License);
}
