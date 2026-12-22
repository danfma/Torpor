using System;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Sql;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.Inheritance.Mapped;

/// <summary>
/// Live PostgreSQL scenarios for the discriminator predicate of subtype queries (ADR-0034, Section 5),
/// over generated persistence. Every row of a scenario carries a name of its own, so the counts read
/// no other scenario's rows. A suite inherits these tests with <c>[InheritsTests]</c>.
/// </summary>
public abstract class TphCriteriaScenarios(ScenarioDatabase database)
{
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task SubtypeQueriesReadAndCountOnlyTheirSubtree(SessionApi api)
    {
        await using var dataSource = await GeneratedHierarchyDatabase.OpenAsync(database);
        var factory = Factory(dataSource);
        var name = await SeedAssetsAsync(factory, api);

        await using var session = factory.OpenSession(TenantScope.Global);

        var laptops = session.Query<Laptop>().Where(LaptopColumns.Name.Eq(name));
        var equipment = session.Query<Equipment>().Where(EquipmentColumns.Name.Eq(name));
        var servers = session.Query<Server>().Where(ServerColumns.Name.Eq(name));
        var everything = session.Query<Asset>().Where(AssetColumns.Name.Eq(name));

        await Assert.That(await Count(laptops, api)).IsEqualTo(3);
        await Assert.That(await Count(equipment, api)).IsEqualTo(4);
        await Assert.That(await Count(servers, api)).IsEqualTo(1);
        await Assert.That(await Count(everything, api)).IsEqualTo(5);

        var read = await List(equipment.OrderBy(EquipmentColumns.Cost.Asc()), api);

        await Assert
            .That(string.Join(',', read.Select(asset => asset.GetType().Name).Order()))
            .IsEqualTo("Laptop,Laptop,RuggedLaptop,Server");

        var page = await List(laptops.OrderBy(LaptopColumns.Cost.Asc()).Skip(1).Take(1), api);

        await Assert.That(page.Count).IsEqualTo(1);
        await Assert.That(page[0]).IsAssignableTo<Laptop>();

        // A column the subclass declares, next to one it inherits from each ancestor.
        var one = laptops
            .Where(LaptopColumns.Code.Eq(page[0].Code))
            .Where(LaptopColumns.Serial.Like("SN-%"));

        await Assert.That(await Count(one, api)).IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task SubtypeQueriesShareTheTrackedInstanceAndLockOnlyTheirRows(SessionApi api)
    {
        await using var dataSource = await GeneratedHierarchyDatabase.OpenAsync(database);
        var factory = Factory(dataSource);
        var name = await SeedAssetsAsync(factory, api);

        await using var session = factory.OpenSession(TenantScope.Global);
        await using var transaction = await session.BeginTransactionAsync();

        var server = (await List(session.Query<Server>().Where(ServerColumns.Name.Eq(name)), api))[
            0
        ];

        var locked = await List(
            session
                .Query<Server>()
                .Where(ServerColumns.Name.Eq(name))
                .SetLockMode(LockMode.Upgrade),
            api
        );

        await Assert.That(ReferenceEquals(server, locked.Single())).IsTrue();

        // Another transaction can still lock the rows of the other types.
        await GeneratedHierarchyDatabase.ExecuteAsync(
            dataSource,
            $"SELECT id FROM tph_gen.assets WHERE name = '{name}' AND asset_kind <> 'server' FOR UPDATE NOWAIT"
        );

        var readOnly = await List(
            session
                .Query<SoftwareLicense>()
                .Where(SoftwareLicenseColumns.Name.Eq(name))
                .SetReadOnly(true),
            api
        );

        await Assert.That(session.IsReadOnly(readOnly.Single())).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task NativeQueriesOfASubtypeRefuseASiblingRow(SessionApi api)
    {
        await using var dataSource = await GeneratedHierarchyDatabase.OpenAsync(database);
        var factory = Factory(dataSource);
        var name = await SeedAssetsAsync(factory, api);

        await using var session = factory.OpenSession(TenantScope.Global);

        var servers = await List(
            session
                .CreateSQLQuery(
                    $"SELECT id, version, asset_kind, name, cost, serial, laptop_code, width, height, rating, server_code, role, spec, salvage, seats FROM tph_gen.assets WHERE name = {name} AND asset_kind = 'server'"
                )
                .AddEntity<Server>(),
            api
        );

        await Assert.That(servers.Count).IsEqualTo(1);

        await Assert
            .That(async () =>
                await List(
                    session
                        .CreateSQLQuery(
                            $"SELECT id, version, asset_kind, name, cost, serial, laptop_code, width, height, rating, server_code, role, spec, salvage, seats FROM tph_gen.assets WHERE name = {name}"
                        )
                        .AddEntity<Server>(),
                    api
                )
            )
            .Throws<WrongClassException>();

        // A tracked server whose row the query says is a license is refused as well.
        await Assert
            .That(async () =>
                await List(
                    session
                        .CreateSQLQuery(
                            $"SELECT id, version, 'license' AS asset_kind, name, cost, serial, laptop_code, width, height, rating, server_code, role, spec, salvage, seats FROM tph_gen.assets WHERE name = {name} AND asset_kind = 'server'"
                        )
                        .AddEntity<Server>(),
                    api
                )
            )
            .Throws<WrongClassException>();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TenantScopedSubtypeQueriesKeepBothPredicates(SessionApi api)
    {
        await using var dataSource = await GeneratedHierarchyDatabase.OpenAsync(database);
        var factory = Factory(dataSource);
        var tenant = TenantIdentifier.From(Guid.NewGuid());
        var other = TenantIdentifier.From(Guid.NewGuid());

        foreach (var owner in new[] { tenant, other })
        {
            await using var seed = factory.OpenSession(owner);

            seed.Add(new WorkTicket(Guid.NewGuid(), "standard"));
            seed.Add(new EscalatedTicket(Guid.NewGuid(), "escalated", 2));
            await seed.Flush(api);
        }

        await using var session = factory.OpenSession(tenant);

        var escalated = session.Query<EscalatedTicket>();

        await Assert.That(await Count(escalated, api)).IsEqualTo(1);
        await Assert.That(await Count(session.Query<WorkTicket>(), api)).IsEqualTo(2);
        await Assert.That((await List(escalated, api)).Single().Level).IsEqualTo(2);
    }

    [Test]
    public async Task StatelessSubtypeQueriesFilterByTheDiscriminator()
    {
        await using var dataSource = await GeneratedHierarchyDatabase.OpenAsync(database);
        var factory = Factory(dataSource);
        var name = await SeedAssetsAsync(factory, SessionApi.Async);

        await using var session = factory.OpenStatelessSession(TenantScope.Global);

        var laptops = session.Query<Laptop>().Where(LaptopColumns.Name.Eq(name));

        await Assert.That(await laptops.CountAsync()).IsEqualTo(3);
        await Assert.That((await laptops.ListAsync()).Count).IsEqualTo(3);
    }

    /// <summary>
    /// One row per discriminator kind next to one of another value, which the subtype query must
    /// leave out.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task SubtypeQueriesFilterEveryDiscriminatorKind(SessionApi api)
    {
        await using var dataSource = await GeneratedHierarchyDatabase.OpenAsync(database);
        var factory = Factory(dataSource);
        var meterId = Guid.NewGuid();
        var vipId = Guid.NewGuid();
        var circleId = Guid.NewGuid();
        var leadId = Guid.NewGuid();
        var passId = Guid.NewGuid();
        var otherMeterId = Guid.NewGuid();
        var otherFigureId = Guid.NewGuid();
        var otherWorkerId = Guid.NewGuid();

        await using (var write = factory.OpenSession(TenantScope.Global))
        {
            write.Add<Meter>(new FlowMeter(meterId, 1.25m));
            write.Add(new EntryPass(passId));
            write.Add<EntryPass>(new VipPass(vipId, "north"));
            write.Add<Figure>(new Circle(circleId, 2.5));
            write.Add<Worker>(new Lead(leadId, "core"));
            await write.Flush(api);
        }

        // Values no mapped class of these abstract roots has, or has only in the database's check.
        await GeneratedHierarchyDatabase.ExecuteAsync(
            dataSource,
            $"INSERT INTO tph_gen.meters (id, kind) VALUES ('{otherMeterId}', 8); "
                + $"INSERT INTO tph_gen.figures (id, shape) VALUES ('{otherFigureId}', 4); "
                + $"INSERT INTO tph_gen.workers (id, grade) VALUES ('{otherWorkerId}', 'junior')"
        );

        await using var session = factory.OpenSession(TenantScope.Global);

        var meters = session
            .Query<FlowMeter>()
            .Where(FlowMeterColumns.Id.In(meterId, otherMeterId));

        var passes = session.Query<VipPass>().Where(VipPassColumns.Id.In(vipId, passId));
        var circles = session.Query<Circle>().Where(CircleColumns.Id.In(circleId, otherFigureId));
        var leads = session.Query<Lead>().Where(LeadColumns.Id.In(leadId, otherWorkerId));

        await Assert.That(await Count(meters, api)).IsEqualTo(1);
        await Assert.That((await List(meters, api)).Single().Id).IsEqualTo(meterId);
        await Assert.That(await Count(passes, api)).IsEqualTo(1);
        await Assert.That((await List(passes, api)).Single().Id).IsEqualTo(vipId);
        await Assert.That(await Count(circles, api)).IsEqualTo(1);
        await Assert.That((await List(circles, api)).Single().Id).IsEqualTo(circleId);
        await Assert.That(await Count(leads, api)).IsEqualTo(1);
        await Assert.That((await List(leads, api)).Single().Id).IsEqualTo(leadId);
    }

    private static SessionFactory Factory(NpgsqlDataSource dataSource) =>
        SessionFactory.Create(NpgsqlProvider.Create(dataSource), TorporMappings.AddTo);

    private static async ValueTask<long> Count<TEntity>(ICriteria<TEntity> criteria, SessionApi api)
        where TEntity : class =>
        api == SessionApi.Sync ? criteria.Count() : await criteria.CountAsync();

    private static async ValueTask<System.Collections.Generic.IList<TEntity>> List<TEntity>(
        ICriteria<TEntity> criteria,
        SessionApi api
    )
        where TEntity : class =>
        api == SessionApi.Sync ? criteria.List() : await criteria.ListAsync();

    private static ValueTask<System.Collections.Generic.IList<TEntity>> List<TEntity>(
        Torpor.Sessions.Queries.ISQLQuery<TEntity> query,
        SessionApi api
    )
        where TEntity : class => query.List(api);

    private static async Task<string> SeedAssetsAsync(SessionFactory factory, SessionApi api)
    {
        var name = Guid.NewGuid().ToString("N");

        await using var session = factory.OpenSession(TenantScope.Global);

        session.Add(new Laptop(Guid.NewGuid(), name, "L-1", new Dimensions(35, null)));
        session.Add(new Laptop(Guid.NewGuid(), name, "L-2", new Dimensions(36, 1)));
        session.Add(new RuggedLaptop(Guid.NewGuid(), name, "R-1", 8));

        session.Add(
            new Server(Guid.NewGuid(), name, "S-1", AssetRole.WebServer, new AssetSpec("acme", 32))
        );

        session.Add(new SoftwareLicense(Guid.NewGuid(), name, 10));
        await session.Flush(api);

        return name;
    }
}
