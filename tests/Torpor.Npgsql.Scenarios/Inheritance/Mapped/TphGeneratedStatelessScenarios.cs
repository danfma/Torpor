using System;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Diagnostics;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.Inheritance.Mapped;

/// <summary>
/// Live PostgreSQL scenarios of the stateless session over a generated table-per-hierarchy mapping
/// (ADR-0034, Slices 4 and 6), with and without column arrays. A suite inherits them with
/// <c>[InheritsTests]</c>.
/// </summary>
public abstract class TphGeneratedStatelessScenarios(ScenarioDatabase database)
{
    private const string AssetRow = """
        SELECT asset_kind, version::text, name, laptop_code, width::text, server_code, role,
            spec ->> 'Cores', seats::text
        FROM tph_gen.assets
        WHERE id = $1
        """;

    [Test]
    [MatrixDataSource]
    public async Task WritesAndReadsMixedTypesOfAGeneratedHierarchy(
        SessionApi api,
        [Matrix(true, false)] bool arrays
    )
    {
        await using var dataSource = await OpenAsync(arrays);
        var log = new ExecutedStatementLog();

        var factory = SessionFactory.Create(
            NpgsqlProvider.Create(dataSource),
            TorporMappings.AddTo,
            TenantIsolation.None,
            new SessionDiagnostics { LoggerFactory = log }
        );

        var work = new Laptop(Guid.NewGuid(), "work", "L-1", new Dimensions(35, null));
        var home = new Laptop(Guid.NewGuid(), "home", "L-2", new Dimensions(33, 2));
        var build = Server("build", "S-1");
        var backup = Server("backup", "S-2");
        var license = new SoftwareLicense(Guid.NewGuid(), "ide", 10);
        var rugged = new RuggedLaptop(Guid.NewGuid(), "field", "R-1", 8);
        Asset[] batch = [work, build, license, home, backup];

        await using var session = factory.OpenStatelessSession(TenantScope.Global);

        await session.Insert<Asset>(api, rugged);
        await session.InsertMultiple<Asset>(api, batch);

        await Assert
            .That(await RowAsync(dataSource, work))
            .IsEqualTo("laptop|1|work|L-1|35|NULL|NULL|NULL|NULL");

        work.Code = "L-10";
        home.Size = new Dimensions(34, 3);
        build.Spec = new AssetSpec("acme", 64);
        backup.Role = AssetRole.DatabaseServer;
        license.Seats = null;

        await session.UpdateMultiple<Asset>(api, batch);

        // One column-array statement for each type with two rows, none without arrays.
        await Assert.That(log.ColumnArrayUpdates).IsEqualTo(arrays ? 2 : 0);

        await Assert
            .That(await RowAsync(dataSource, work))
            .IsEqualTo("laptop|2|work|L-10|35|NULL|NULL|NULL|NULL");

        await Assert
            .That(await RowAsync(dataSource, home))
            .IsEqualTo("laptop|2|home|L-2|34|NULL|NULL|NULL|NULL");

        await Assert
            .That(await RowAsync(dataSource, build))
            .IsEqualTo("server|2|build|NULL|NULL|S-1|web_server|64|NULL");

        await Assert
            .That(await RowAsync(dataSource, backup))
            .IsEqualTo("server|2|backup|NULL|NULL|S-2|database_server|32|NULL");

        await Assert
            .That(await RowAsync(dataSource, license))
            .IsEqualTo("license|2|ide|NULL|NULL|NULL|NULL|NULL|NULL");

        // Get of a subtype returns that type or one below it, and refuses a sibling.
        await Assert.That(await session.Get<Laptop, Guid>(api, rugged.Id)).IsTypeOf<RuggedLaptop>();

        var server = await session.Get<Server, Guid>(api, build.Id);

        await Assert.That(server!.Spec).IsEqualTo(new AssetSpec("acme", 64));

        await Assert
            .That(async () => await session.Get<Server, Guid>(api, work.Id))
            .Throws<WrongClassException>();

        var laptops = session
            .Query<Laptop>()
            .Where(LaptopColumns.Id.In(work.Id, home.Id, rugged.Id, build.Id, license.Id));

        var read = api == SessionApi.Sync ? laptops.List() : await laptops.ListAsync();

        await Assert
            .That(string.Join(',', read.Select(laptop => laptop.Id).Order()))
            .IsEqualTo(string.Join(',', new[] { work.Id, home.Id, rugged.Id }.Order()));

        var native = session
            .CreateSQLQuery(
                $"SELECT id, version, asset_kind, name, cost, serial, laptop_code, width, height, rating, server_code, role, spec, salvage, seats FROM tph_gen.assets WHERE id = {backup.Id}"
            )
            .AddEntity<Server>();

        var added = await native.List(api);

        await Assert.That(added.Single().Role).IsEqualTo(AssetRole.DatabaseServer);

        await GeneratedHierarchyDatabase.ExecuteAsync(
            dataSource,
            $"UPDATE tph_gen.assets SET server_code = 'S-9' WHERE id = '{build.Id}'"
        );

        await session.Refresh(api, server);

        await Assert.That(server.Code).IsEqualTo("S-9");

        await session.Delete(api, rugged);

        await Assert.That(await RowAsync(dataSource, rugged)).IsEqualTo("");
    }

    private static Server Server(string name, string code) =>
        new(Guid.NewGuid(), name, code, AssetRole.WebServer, new AssetSpec("acme", 32));

    private static Task<string> RowAsync(NpgsqlDataSource dataSource, Asset asset) =>
        GeneratedHierarchyDatabase.RowAsync(dataSource, AssetRow, asset.Id);

    // The shared setup creates the tables; the session's own data source decides about arrays.
    private async Task<NpgsqlDataSource> OpenAsync(bool arrays)
    {
        await using (await GeneratedHierarchyDatabase.OpenAsync(database)) { }

        var builder = new NpgsqlSlimDataSourceBuilder(database.ConnectionString);

        return (arrays ? builder.EnableArrays() : builder).Build();
    }
}
