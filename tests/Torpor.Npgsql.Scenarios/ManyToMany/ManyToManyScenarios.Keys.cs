using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.Diagnostics;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Testing.ManyToMany;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.ManyToMany;

/// <content>Stateless fetches, tenants and composite keys.</content>
public abstract partial class ManyToManyScenarios
{
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AStatelessFetchReadsEveryColumnAndGivesEachOwnerItsOwnInstance(SessionApi api)
    {
        await EnsureSchemaAsync();

        await using var source = OpenSource();

        var (first, second, shared, _) = await SeedCoursesAsync();

        await using var session = CreateFactory(source.DataSource).OpenStatelessSession();

        var criteria = session.Query<M2mCourse>().Fetch(M2mCourseAssociations.Tags);
        var all = api == SessionApi.Sync ? criteria.List() : await criteria.ListAsync();

        var mine = all.Single(c => c.Id == first).Tags.Single(t => t.Id == shared);
        var theirs = all.Single(c => c.Id == second).Tags.Single();

        await Assert.That(mine.Title).IsEqualTo("shared");
        await Assert.That(mine.Rank).IsEqualTo(7);
        await Assert.That(theirs).IsNotSameReferenceAs(mine);
        await Assert.That(all.Single(c => c.Id == first).Tags.IsReadOnly).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ATenantReadsOnlyItsOwnLinksToGlobalTargets(SessionApi api)
    {
        await EnsureSchemaAsync();

        await using var source = OpenSource();

        var (tenant, other) = (Guid.NewGuid(), Guid.NewGuid());
        var (account, second) = (Guid.NewGuid(), Guid.NewGuid());
        var (mine, theirs) = (Guid.NewGuid(), Guid.NewGuid());

        await ExecuteAsync(
            $"""
            INSERT INTO m2m_tags VALUES ('{mine}', 'mine', 1), ('{theirs}', 'theirs', 1);
            INSERT INTO m2m_accounts VALUES ('{account}', '{tenant}'), ('{second}', '{tenant}');
            INSERT INTO m2m_account_tags VALUES
                ('{account}', '{mine}', '{tenant}'),
                ('{second}', '{mine}', '{tenant}'),
                ('{account}', '{theirs}', '{other}');
            """
        );

        var factory = CreateTenantFactory(source.DataSource);

        await using var session = factory.OpenSession(TenantIdentifier.From(tenant));

        var lazy = (await session.Get<M2mAccount, Guid>(api, account))!;

        await session.Initialize(api, lazy.Tags);

        await Assert.That(Titles(lazy.Tags)).IsEqualTo("mine");

        await using var stateless = factory.OpenStatelessSession(TenantIdentifier.From(tenant));

        var criteria = stateless.Query<M2mAccount>().Fetch(M2mAccountAssociations.Tags);
        var all = api == SessionApi.Sync ? criteria.List() : await criteria.ListAsync();

        await Assert.That(Titles(all.Single(a => a.Id == account).Tags)).IsEqualTo("mine");
        await Assert.That(Titles(all.Single(a => a.Id == second).Tags)).IsEqualTo("mine");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ATenantReadsNeitherAnotherTenantsLinkNorItsTarget(SessionApi api)
    {
        await EnsureSchemaAsync();

        await using var source = OpenSource();

        var (tenant, other) = (Guid.NewGuid(), Guid.NewGuid());
        var (project, second) = (Guid.NewGuid(), Guid.NewGuid());
        var (ann, bob, eve) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        // Eve belongs to the other tenant but is linked by this tenant's row; Bob's link is the other's.
        await ExecuteAsync(
            $"""
            INSERT INTO m2m_projects VALUES ('{project}', '{tenant}'), ('{second}', '{tenant}');
            INSERT INTO m2m_members VALUES
                ('{ann}', '{tenant}', 'ann'), ('{bob}', '{tenant}', 'bob'), ('{eve}', '{other}', 'eve');
            INSERT INTO m2m_project_members VALUES
                ('{project}', '{ann}', '{tenant}'),
                ('{project}', '{bob}', '{other}'),
                ('{project}', '{eve}', '{tenant}'),
                ('{second}', '{ann}', '{tenant}');
            """
        );

        await using var session = CreateTenantFactory(source.DataSource)
            .OpenSession(TenantIdentifier.From(tenant));

        var one = (await session.Get<M2mProject, Guid>(api, project))!;

        await session.Initialize(api, one.Members);

        await Assert.That(one.Members.Single().Name).IsEqualTo("ann");

        var two = (await session.Get<M2mProject, Guid>(api, second))!;
        var criteria = session.Query<M2mProject>().Fetch(M2mProjectAssociations.Members);
        var all = api == SessionApi.Sync ? criteria.List() : await criteria.ListAsync();

        await Assert.That(all.Count).IsEqualTo(2);
        await Assert.That(two.Members.Single()).IsSameReferenceAs(one.Members.Single());

        // A fresh session, so both owners are unloaded and one array select reads them.
        await using var fetching = CreateTenantFactory(source.DataSource)
            .OpenSession(TenantIdentifier.From(tenant));

        var fetch = fetching.Query<M2mProject>().Fetch(M2mProjectAssociations.Members);
        var fetched = api == SessionApi.Sync ? fetch.List() : await fetch.ListAsync();

        await Assert
            .That(string.Join(',', fetched.SelectMany(p => p.Members).Select(m => m.Name)))
            .IsEqualTo("ann,ann");

        // From the inverse side, which reads the owning side's tenant column, not its own.
        await using var inverse = CreateTenantFactory(source.DataSource)
            .OpenSession(TenantIdentifier.From(tenant));

        var member = (await inverse.Get<M2mMember, Guid>(api, ann))!;

        await inverse.Initialize(api, member.Projects);

        await Assert
            .That(string.Join(',', member.Projects.Select(p => p.Id).Order()))
            .IsEqualTo(string.Join(',', new[] { project, second }.Order()));

        // Bob and the first project are this tenant's; only their link is the other tenant's.
        var colleague = (await inverse.Get<M2mMember, Guid>(api, bob))!;

        await inverse.Initialize(api, colleague.Projects);

        await Assert.That(colleague.Projects.Count).IsEqualTo(0);

        // The array select, from the inverse side.
        await using var selecting = CreateTenantFactory(source.DataSource)
            .OpenStatelessSession(TenantIdentifier.From(tenant));

        var query = selecting.Query<M2mMember>().Fetch(M2mMemberAssociations.Projects);
        var members = api == SessionApi.Sync ? query.List() : await query.ListAsync();

        await Assert
            .That(
                string.Join(
                    ',',
                    members.Single(m => m.Id == ann).Projects.Select(p => p.Id).Order()
                )
            )
            .IsEqualTo(string.Join(',', new[] { project, second }.Order()));

        await Assert.That(members.Single(m => m.Id == bob).Projects.Count).IsEqualTo(0);

        await using var others = CreateTenantFactory(source.DataSource)
            .OpenSession(TenantIdentifier.From(other));

        var stranger = (await others.Get<M2mMember, Guid>(api, eve))!;

        await others.Initialize(api, stranger.Projects);

        await Assert.That(stranger.Projects.Count).IsEqualTo(0);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CompositeKeysWithANativeEnumLoadAloneInABatchAndByFetch(SessionApi api)
    {
        await EnsureSchemaAsync();

        var number = Random.Shared.Next(1, 1_000_000);
        var north = new M2mRouteKey(M2mRegion.North, number);
        var south = new M2mRouteKey(M2mRegion.South, number);
        var zone = $"z{Guid.NewGuid():N}";

        await ExecuteAsync(
            $"""
            INSERT INTO m2m_routes VALUES ('North', {number}), ('South', {number});
            INSERT INTO m2m_stops VALUES ('{zone}', 1, 'dock'), ('{zone}', 2, 'gate');
            INSERT INTO m2m_route_stops VALUES
                ('North', {number}, '{zone}', 1),
                ('North', {number}, '{zone}', 2),
                ('South', {number}, '{zone}', 2);
            """
        );

        var log = new CommandLog();

        await using var source = ObservedDataSource.Open(
            database,
            "m2m-composite",
            null,
            null,
            log
        );

        var factory = CreateFactory(source.DataSource);

        await using (var alone = factory.OpenSession())
        {
            var route = (await alone.Get<M2mRoute, M2mRouteKey>(api, north))!;

            await alone.Initialize(api, route.Stops);

            await Assert.That(Names(route.Stops)).IsEqualTo("dock,gate");
        }

        await using (var batched = factory.OpenSession())
        {
            var one = (await batched.Get<M2mRoute, M2mRouteKey>(api, north))!;
            var two = (await batched.Get<M2mRoute, M2mRouteKey>(api, south))!;
            var start = log.Statements.Length;

            await batched.Initialize(api, one.Stops);

            await Assert.That(log.Statements[start..]).Contains("unnest");
            await Assert.That(Statements(log, start)).IsEqualTo(1);
            await Assert.That(Names(two.Stops)).IsEqualTo("gate");
        }

        await using (var fetching = factory.OpenSession())
        {
            var criteria = fetching.Query<M2mRoute>().Fetch(M2mRouteAssociations.Stops);
            var all = api == SessionApi.Sync ? criteria.List() : await criteria.ListAsync();

            await Assert.That(Names(all.Single(r => r.Id == north).Stops)).IsEqualTo("dock,gate");
            await Assert.That(Names(all.Single(r => r.Id == south).Stops)).IsEqualTo("gate");
        }

        await using (var stateless = factory.OpenStatelessSession())
        {
            var criteria = stateless.Query<M2mRoute>().Fetch(M2mRouteAssociations.Stops);
            var all = api == SessionApi.Sync ? criteria.List() : await criteria.ListAsync();

            await Assert.That(Names(all.Single(r => r.Id == north).Stops)).IsEqualTo("dock,gate");
        }
    }
}
