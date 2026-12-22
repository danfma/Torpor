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

        var laptops = session.Query<Laptop>().Where(Named<Laptop>(name));
        var equipment = session.Query<Equipment>().Where(Named<Equipment>(name));
        var servers = session.Query<Server>().Where(Named<Server>(name));
        var everything = session.Query<Asset>().Where(Named<Asset>(name));

        await Assert.That(await Count(laptops, api)).IsEqualTo(3);
        await Assert.That(await Count(equipment, api)).IsEqualTo(4);
        await Assert.That(await Count(servers, api)).IsEqualTo(1);
        await Assert.That(await Count(everything, api)).IsEqualTo(5);

        var read = await List(equipment.OrderBy(Cost<Equipment>().Asc()), api);

        await Assert
            .That(string.Join(',', read.Select(asset => asset.GetType().Name).Order()))
            .IsEqualTo("Laptop,Laptop,RuggedLaptop,Server");

        var page = await List(laptops.OrderBy(Cost<Laptop>().Asc()).Skip(1).Take(1), api);

        await Assert.That(page.Count).IsEqualTo(1);
        await Assert.That(page[0]).IsAssignableTo<Laptop>();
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

        var server = (await List(session.Query<Server>().Where(Named<Server>(name)), api))[0];
        var locked = await List(
            session.Query<Server>().Where(Named<Server>(name)).SetLockMode(LockMode.Upgrade),
            api
        );

        await Assert.That(ReferenceEquals(server, locked.Single())).IsTrue();

        var readOnly = await List(
            session.Query<SoftwareLicense>().Where(Named<SoftwareLicense>(name)).SetReadOnly(true),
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

        var laptops = session.Query<Laptop>().Where(Named<Laptop>(name));

        await Assert.That(await laptops.CountAsync()).IsEqualTo(3);
        await Assert.That((await laptops.ListAsync()).Count).IsEqualTo(3);
    }

    private static SessionFactory Factory(NpgsqlDataSource dataSource) =>
        SessionFactory.Create(NpgsqlProvider.Create(dataSource), static catalog =>
        {
            catalog.Add<AssetPersistence, Asset, Guid, AssetSnapshot>();
            catalog.AddSubclass<Asset, Equipment>(
                DiscriminatorFilter.Of("laptop", "rugged", "server")
            );
            catalog.AddSubclass<Asset, Laptop>(DiscriminatorFilter.Of("laptop", "rugged"));
            catalog.AddSubclass<Asset, RuggedLaptop>(DiscriminatorFilter.Of("rugged"));
            catalog.AddSubclass<Asset, Server>(DiscriminatorFilter.Of("server"));
            catalog.AddSubclass<Asset, SoftwareLicense>(DiscriminatorFilter.Of("license"));
            catalog.Add<WorkTicketPersistence, WorkTicket, Guid, WorkTicketSnapshot>();
            catalog.AddSubclass<WorkTicket, EscalatedTicket>(
                DiscriminatorFilter.NativeEnum("tph_gen.ticket_kind", "escalated")
            );
        });

    private static Criterion<TEntity> Named<TEntity>(string name)
        where TEntity : Asset =>
        Column<TEntity, string>
            .Generated(AssetPersistence.CriteriaShape, OrdinalOf("name"), static (value, sink) =>
                sink.Add(value)
            )
            .Eq(name);

    private static Column<TEntity, decimal> Cost<TEntity>()
        where TEntity : Asset =>
        Column<TEntity, decimal>.Generated(
            AssetPersistence.CriteriaShape,
            OrdinalOf("cost"),
            static (value, sink) => sink.Add(value)
        );

    private static int OrdinalOf(string column)
    {
        var ordinal = 0;

        while (AssetPersistence.CriteriaShape.ColumnAt(ordinal) != column)
        {
            ordinal++;
        }

        return ordinal;
    }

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
