using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.Diagnostics;
using Torpor.Npgsql.Scenarios.Topics;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql.Providers;
using Torpor.Testing.Publishing.Tenancy;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.Tenancy.Routing;

/// <summary>
/// Physical tenant routing on real PostgreSQL (ADR-0013, Decisions 1 to 3): two databases and two
/// schemas hold the same identifiers, one compiled catalog serves both, and every operation of a
/// session reaches only the route its tenant resolved to. The same scenarios run under JIT and
/// Native AOT.
/// </summary>
public abstract class TenantRoutingScenarios(ScenarioDatabase database)
{
    [Test]
    [Arguments(RouteKind.Database, SessionApi.Sync, false)]
    [Arguments(RouteKind.Database, SessionApi.Async, false)]
    [Arguments(RouteKind.Database, SessionApi.Sync, true)]
    [Arguments(RouteKind.Database, SessionApi.Async, true)]
    [Arguments(RouteKind.Schema, SessionApi.Sync, false)]
    [Arguments(RouteKind.Schema, SessionApi.Async, false)]
    [Arguments(RouteKind.Schema, SessionApi.Sync, true)]
    [Arguments(RouteKind.Schema, SessionApi.Async, true)]
    public async Task EveryOperationRunsOnTheTenantsRoute(
        RouteKind kind,
        SessionApi api,
        bool inTransaction
    )
    {
        await using var tenants = await RoutedTenants.CreateAsync(database, kind);
        var factory = tenants.Factory();
        var added = $"added-{Guid.NewGuid():N}";

        foreach (var (route, label) in tenants.Routes)
        {
            await using var session = factory.OpenSession(route.Tenant);
            var transaction = inTransaction ? await session.Begin(api) : null;

            // Get, of a global mapping (isolated by the route alone) and of a tenant-owned one.
            var topic = (await session.Get<Topic, string>(api, RoutedTenants.SharedTopic))!;
            var folder = (await session.Get<TenantFolder, Guid>(api, tenants.Folder))!;

            await Assert.That(topic.Title).IsEqualTo(label);
            await Assert.That(folder.Title).IsEqualTo(label);
            await Assert.That(folder.Tenant).IsEqualTo(route.Tenant.Value);

            // Criteria.
            var query = session
                .Query<TenantFolder>()
                .Where(TenantFolderColumns.Id.Eq(tenants.Folder));

            var listed = api == SessionApi.Async ? await query.ListAsync() : query.List();
            var count = api == SessionApi.Async ? await query.CountAsync() : query.Count();

            await Assert.That(listed.Single()).IsSameReferenceAs(folder);
            await Assert.That(count).IsEqualTo(1L);

            // Associations: the reference's key and the collection load on the same route.
            var document = (await session.Get<TenantDocument, Guid>(api, tenants.Document))!;

            await Assert
                .That(await session.Get<TenantFolder, Guid>(api, document.Folder.Key))
                .IsSameReferenceAs(folder);
            await Assert.That(folder.Documents.Single()).IsSameReferenceAs(document);
            await Assert.That(document.Title).IsEqualTo($"{label} child");

            // Native SQL, and the explicit tenant-bound native query of Decision 7.
            var tenant = session.TenantIdentifier!.Value;

            var nativeTitle = await session
                .CreateSQLQuery(
                    $"SELECT title FROM topics WHERE code = {RoutedTenants.SharedTopic}"
                )
                .UniqueResult<string>(api);

            var owned = await session
                .CreateSQLQuery(
                    $"SELECT count(*) FROM tenant_folders WHERE tenant_id = {tenant.Value}"
                )
                .UniqueResult<long>(api);

            var all = await session
                .CreateSQLQuery($"SELECT count(*) FROM tenant_folders")
                .UniqueResult<long>(api);

            await Assert.That(nativeTitle).IsEqualTo(label);
            await Assert.That(owned).IsEqualTo(1L);
            await Assert.That(all).IsEqualTo(1L);

            // Flush: an update, two inserts (a batch on this route) and a delete.
            topic.Retitle($"{label} changed");
            folder.Retitle($"{label} folder changed");
            session.Add(new Topic(added, label));
            session.Add(new Topic($"{added}-2", label));
            session.Delete(document);
            await session.Flush(api);

            if (transaction is not null)
            {
                await transaction.Commit(api);
            }
        }

        foreach (var (route, label) in tenants.Routes)
        {
            await Assert
                .That(await route.TopicTitleAsync(RoutedTenants.SharedTopic))
                .IsEqualTo($"{label} changed");

            await Assert
                .That(await route.FolderTitleAsync(tenants.Folder))
                .IsEqualTo($"{label} folder changed");

            await Assert.That(await route.TopicTitleAsync(added)).IsEqualTo(label);
            await Assert.That(await route.TopicTitleAsync($"{added}-2")).IsEqualTo(label);
            await Assert.That(await route.TopicCountAsync()).IsEqualTo(3L);
            await Assert.That(await route.DocumentCountAsync()).IsEqualTo(0L);
        }

        // The template compiled the catalog and never executed anything.
        await Assert.That(tenants.TemplateStatements).IsEqualTo("");
    }

    [Test]
    [Arguments(RouteKind.Database)]
    [Arguments(RouteKind.Schema)]
    public async Task RoutesShareOneCompiledCatalog(RouteKind kind)
    {
        await using var tenants = await RoutedTenants.CreateAsync(database, kind);
        var registrations = 0;

        var factory = RoutedCatalog.Factory(
            tenants.Template,
            catalog =>
            {
                registrations++;
                RoutedCatalog.AddTo(catalog);
            },
            KeyValuePair.Create(tenants.A.Tenant, tenants.A.Provider),
            KeyValuePair.Create(tenants.B.Tenant, tenants.B.Provider)
        );

        // Compiling and opening contacted no database: not the template, not a route.
        await using var a = factory.OpenSession(tenants.A.Tenant);
        await using var b = factory.OpenSession(tenants.B.Tenant);

        await Assert.That(tenants.TemplateStatements).IsEqualTo("");
        await Assert.That(tenants.A.Statements + tenants.B.Statements).IsEqualTo("");
        await Assert.That(await tenants.A.Backends.CountAsync()).IsEqualTo(0L);
        await Assert.That(await tenants.B.Backends.CountAsync()).IsEqualTo(0L);

        await Assert.That(a.Get<Topic, string>(RoutedTenants.SharedTopic)!.Title).IsEqualTo("A");
        await Assert.That(b.Get<Topic, string>(RoutedTenants.SharedTopic)!.Title).IsEqualTo("B");

        // One registration served both routes, and both sent the same cached statement text.
        await Assert.That(registrations).IsEqualTo(1);
        await Assert.That(Selects(tenants.A.Statements)).IsEqualTo(Selects(tenants.B.Statements));
        await Assert.That(Selects(tenants.A.Statements)).Contains("FROM \"topics\"");
    }

    [Test]
    [Arguments(RouteKind.Database)]
    [Arguments(RouteKind.Schema)]
    public async Task UnknownAndIncompatibleRoutesFailBeforeSql(RouteKind kind)
    {
        await using var tenants = await RoutedTenants.CreateAsync(database, kind);
        var incompatible = TenantIdentifier.From(Guid.NewGuid());

        // The same driver and dialect type, but another binder instance than the compiled catalog's.
        var factory = RoutedCatalog.Factory(
            tenants.Template,
            RoutedCatalog.AddTo,
            KeyValuePair.Create(tenants.A.Tenant, tenants.A.Provider)
        );

        var mixed = SessionFactory.Create(
            tenants.Template,
            RoutedCatalog.AddTo,
            TenantIsolation.Database(
                new SingleRoute(
                    incompatible,
                    tenants.B.Provider with
                    {
                        Binder = new RecordingNpgsqlBinder(),
                    }
                )
            )
        );

        await Assert
            .That(() => factory.OpenSession(tenants.B.Tenant))
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("No database route");

        await Assert
            .That(() => mixed.OpenSession(incompatible))
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("dialect and binder");

        await Assert
            .That(() => mixed.OpenSession(tenants.A.Tenant))
            .ThrowsExactly<InvalidOperationException>();

        await Assert.That(() => factory.OpenSession()).ThrowsExactly<InvalidOperationException>();

        await Assert.That(tenants.TemplateStatements).IsEqualTo("");
        await Assert.That(tenants.A.Statements + tenants.B.Statements).IsEqualTo("");
        await Assert.That(await tenants.A.Backends.CountAsync()).IsEqualTo(0L);
        await Assert.That(await tenants.B.Backends.CountAsync()).IsEqualTo(0L);
    }

    [Test]
    [Arguments(RouteKind.Database, SessionApi.Sync)]
    [Arguments(RouteKind.Database, SessionApi.Async)]
    [Arguments(RouteKind.Schema, SessionApi.Sync)]
    [Arguments(RouteKind.Schema, SessionApi.Async)]
    public async Task EachRouteExecutesAsItsOwnProviderSays(RouteKind kind, SessionApi api)
    {
        await using var tenants = await RoutedTenants.CreateAsync(database, kind);

        // Route A batches atomically (NpgsqlProvider's default); route B sends one command per write.
        var factory = RoutedCatalog.Factory(
            tenants.Template,
            RoutedCatalog.AddTo,
            KeyValuePair.Create(tenants.A.Tenant, tenants.A.Provider),
            KeyValuePair.Create(
                tenants.B.Tenant,
                tenants.B.Provider with
                {
                    WriteBatching = WriteBatching.None,
                }
            )
        );

        foreach (var (route, label) in tenants.Routes)
        {
            await using var session = factory.OpenSession(route.Tenant);

            session.Add(new Topic("first", label));
            session.Add(new Topic("second", label));
            await session.Flush(api);

            await Assert.That(await route.TopicTitleAsync("first")).IsEqualTo(label);
            await Assert.That(await route.TopicTitleAsync("second")).IsEqualTo(label);
        }

        await Assert.That(Writes(tenants.A.Statements)).IsEqualTo("BATCH");
        await Assert.That(Writes(tenants.B.Statements)).IsEqualTo("BEGIN,INSERT,INSERT,COMMIT");
    }

    [Test]
    [Arguments(RouteKind.Database, SessionApi.Sync)]
    [Arguments(RouteKind.Database, SessionApi.Async)]
    [Arguments(RouteKind.Schema, SessionApi.Sync)]
    [Arguments(RouteKind.Schema, SessionApi.Async)]
    public async Task AGlobalSessionReadsTheTemplateNotARoute(RouteKind kind, SessionApi api)
    {
        await using var tenants = await RoutedTenants.CreateAsync(database, kind);
        var code = $"global-{Guid.NewGuid():N}";

        await using (
            var seed = database.DataSource.CreateCommand(
                $"INSERT INTO public.topics (code, title) VALUES ('{code}', 'template')"
            )
        )
        {
            await seed.ExecuteNonQueryAsync();
        }

        await tenants.A.SeedTopicAsync(code, "A");
        await tenants.B.SeedTopicAsync(code, "B");

        await using var global = tenants.Factory().OpenSession(TenantScope.Global);

        await Assert
            .That((await global.Get<Topic, string>(api, code))!.Title)
            .IsEqualTo("template");

        await Assert.That(global.TenantIdentifier).IsNull();

        await Assert
            .That(() => global.Query<TenantFolder>())
            .ThrowsExactly<InvalidOperationException>();

        await Assert.That(tenants.A.Statements + tenants.B.Statements).IsEqualTo("");
    }

    [Test]
    [Arguments(RouteKind.Database, SessionApi.Sync)]
    [Arguments(RouteKind.Database, SessionApi.Async)]
    [Arguments(RouteKind.Schema, SessionApi.Sync)]
    [Arguments(RouteKind.Schema, SessionApi.Async)]
    public async Task RollbackAndCancellationStayOnTheRoute(RouteKind kind, SessionApi api)
    {
        await using var tenants = await RoutedTenants.CreateAsync(database, kind);
        var factory = tenants.Factory();
        var code = $"rolled-back-{Guid.NewGuid():N}";

        await using (var session = factory.OpenSession(tenants.A.Tenant))
        {
            // A cancelled token sends nothing and opens nothing, on a route as on a fixed provider.
            using var cancelled = new CancellationTokenSource();

            await cancelled.CancelAsync();

            await Assert
                .That(async () =>
                    await session.GetAsync<Topic, string>(
                        RoutedTenants.SharedTopic,
                        cancelled.Token
                    )
                )
                .Throws<OperationCanceledException>();

            await Assert.That(await tenants.A.Backends.CountAsync()).IsEqualTo(0L);

            var transaction = await session.Begin(api);

            session.Add(new Topic(code, "never committed"));
            await session.Flush(api);
            await transaction.Rollback(api);
        }

        await using (var session = factory.OpenSession(tenants.A.Tenant))
        {
            using var cancellation = new CancellationTokenSource();

            var sleeping = session
                .CreateSQLQuery($"SELECT pg_sleep(30)")
                .ListAsync<string>(cancellation.Token)
                .AsTask();

            await tenants.A.Backends.WaitUntilRunningAsync("SELECT pg_sleep");
            await cancellation.CancelAsync();

            await Assert.That(async () => await sleeping).Throws<OperationCanceledException>();
        }

        await using var after = factory.OpenSession(tenants.A.Tenant);

        await Assert.That(await after.Get<Topic, string>(api, code)).IsNull();

        await Assert
            .That((await after.Get<Topic, string>(api, RoutedTenants.SharedTopic))!.Title)
            .IsEqualTo("A");

        await Assert.That(await tenants.B.TopicTitleAsync(code)).IsNull();
        await Assert.That(tenants.B.Statements).IsEqualTo("");
        await Assert.That(tenants.TemplateStatements).IsEqualTo("");
    }

    /// <summary>The SELECT statements of a log, in order.</summary>
    private static string Selects(string statements) =>
        string.Join(
            '\n',
            statements
                .Split('\n')
                .Where(line => line.StartsWith("SELECT \"", StringComparison.Ordinal))
        );

    /// <summary>The kinds of the write round trips of a log, in order.</summary>
    private static string Writes(string statements) =>
        string.Join(
            ',',
            statements
                .Split('\n')
                .Select(line => line.Split(' ')[0])
                .Where(kind => kind is "BATCH" or "BEGIN" or "INSERT" or "COMMIT" or "ROLLBACK")
        );

    private sealed class SingleRoute(TenantIdentifier tenant, DatabaseProvider provider)
        : IMultiTenancyConnectionProvider
    {
        public DatabaseProvider ResolveProvider(TenantIdentifier asked) =>
            asked == tenant
                ? provider
                : throw new InvalidOperationException("No route is registered for the tenant.");
    }
}
