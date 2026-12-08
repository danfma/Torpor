using System;
using System.Collections.Generic;
using System.Data;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql.Binding;
using Torpor.Sql.Dialects;
using Torpor.Sql.Failures;
using Torpor.Sql.Providers;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sql.Providers;
using Torpor.Tests.Sql.Syntax;

namespace Torpor.Tests.Sessions;

/// <summary>
/// Database routing at session opening (ADR-0013, Decisions 1 and 2) over scripted drivers: one
/// driver per route and one for the template, so a statement on the wrong one is visible.
/// </summary>
public sealed class TenantRoutingTests
{
    private static readonly TenantIdentifier TenantA = TenantIdentifier.From(
        Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa")
    );

    private static readonly TenantIdentifier TenantB = TenantIdentifier.From(
        Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb")
    );

    private static readonly NoopBinder Binder = new();

    [Test]
    public async Task DatabaseStrategyIsReadOnlyVocabulary()
    {
        var routes = new CountingRoutes(new Dictionary<TenantIdentifier, DatabaseProvider>());

        await Assert.That(TenantIsolation.None.Strategy).IsEqualTo(MultiTenancyStrategy.None);
        await Assert.That(TenantIsolation.Column.Strategy).IsEqualTo(MultiTenancyStrategy.Column);

        await Assert
            .That(TenantIsolation.Database(routes).Strategy)
            .IsEqualTo(MultiTenancyStrategy.Database);

        await Assert
            .That(() => TenantIsolation.Database(null!))
            .ThrowsExactly<ArgumentNullException>();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task EachTenantSessionUsesItsResolvedRoute(bool asynchronous)
    {
        var world = new RoutedWorld();
        var factory = world.ColumnFactory();

        foreach (var (tenant, driver) in new[] { (TenantA, world.A), (TenantB, world.B) })
        {
            driver.ReaderFor = _ => Row(tenant.Value);

            await using var session = factory.OpenSession(tenant);

            var widget = asynchronous
                ? await session.GetAsync<TenantWidget, int>(1)
                : session.Get<TenantWidget, int>(1);

            widget!.Name = "changed";

            if (asynchronous)
            {
                await session.FlushAsync();
            }
            else
            {
                session.Flush();
            }

            await Assert.That(session.TenantIdentifier).IsEqualTo(tenant);
            await Assert.That(driver.Events).IsEqualTo("open,execute,execute");
        }

        await Assert.That(world.Template.Events).IsEqualTo("");
        await Assert.That(world.Routes.Resolutions).IsEqualTo(2);
    }

    [Test]
    public async Task TheRouteIsResolvedOncePerSessionAndNeverAgain()
    {
        var world = new RoutedWorld();
        world.A.ReaderFor = _ => Row(TenantA.Value);

        using var session = world.ColumnFactory().OpenSession(TenantA);

        await Assert.That(world.Routes.Resolutions).IsEqualTo(1);
        await Assert.That(world.A.Events).IsEqualTo("");

        using (var first = session.BeginTransaction())
        {
            session.Get<TenantWidget, int>(1)!.Name = "first";
            first.Commit();
        }

        // Rotating the registry affects new sessions only: this one keeps its route.
        world.Routes.Replace(TenantA, world.ProviderB);

        using (var second = session.BeginTransaction())
        {
            session.Get<TenantWidget, int>(1)!.Name = "second";
            second.Commit();
        }

        await Assert.That(world.Routes.Resolutions).IsEqualTo(1);
        await Assert.That(world.A.Commits).IsEqualTo(2);
        await Assert.That(world.B.Events).IsEqualTo("");
        await Assert.That(world.Template.Events).IsEqualTo("");
    }

    [Test]
    public async Task RoutedOnlyCatalogRequiresATenantAndRoutesGlobalMappings()
    {
        var world = new RoutedWorld();
        world.B.ReaderFor = _ => WidgetRow();

        var factory = SessionFactory.Create(
            world.TemplateProvider,
            catalog => catalog.Add<WidgetPersistence, Widget, string, WidgetSnapshot>(),
            TenantIsolation.Database(world.Routes)
        );

        await Assert.That(factory.RequiresTenant).IsTrue();

        await Assert
            .That(() => factory.OpenSession())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("tenant");

        using var session = factory.OpenSession(TenantB);

        await Assert.That(session.Get<Widget, string>("w")).IsNotNull();
        await Assert.That(session.TenantIdentifier).IsEqualTo(TenantB);
        await Assert.That(world.B.Events).IsEqualTo("open,execute");
        await Assert.That(world.A.Events).IsEqualTo("");
        await Assert.That(world.Template.Events).IsEqualTo("");
    }

    [Test]
    public async Task ExplicitGlobalSessionUsesTheTemplateProviderWithoutResolvingARoute()
    {
        var world = new RoutedWorld();
        world.Template.ReaderFor = _ => WidgetRow();

        var factory = SessionFactory.Create(
            world.TemplateProvider,
            catalog => catalog.Add<WidgetPersistence, Widget, string, WidgetSnapshot>(),
            TenantIsolation.Database(world.Routes)
        );

        using var global = factory.OpenSession(TenantScope.Global);

        await Assert.That(global.Get<Widget, string>("w")).IsNotNull();
        await Assert.That(global.TenantIdentifier).IsNull();
        await Assert.That(factory.Provider).IsSameReferenceAs(world.TemplateProvider);
        await Assert.That(world.Template.Events).IsEqualTo("open,execute");
        await Assert.That(world.Routes.Resolutions).IsEqualTo(0);
        await Assert.That(world.A.ConnectionsCreated + world.B.ConnectionsCreated).IsEqualTo(0);
    }

    [Test]
    public async Task InvalidTenantIsRefusedBeforeTheRouteIsAsked()
    {
        var world = new RoutedWorld();
        var factory = world.ColumnFactory();

        await Assert
            .That(() => factory.OpenSession(default(TenantIdentifier)))
            .ThrowsExactly<ArgumentException>();

        await Assert.That(world.Routes.Resolutions).IsEqualTo(0);
    }

    [Test]
    [Arguments(RouteFault.Unknown)]
    [Arguments(RouteFault.Null)]
    [Arguments(RouteFault.AnotherDialect)]
    [Arguments(RouteFault.AnotherBinder)]
    public async Task UnusableRouteFailsAtOpeningWithoutSqlOrFallback(RouteFault fault)
    {
        var world = new RoutedWorld();
        var faulty = new ScriptedDriver { SupportsBatches = true };
        var stranger = TenantIdentifier.From(Guid.NewGuid());

        var factory = world.ColumnFactory();
        var templateProbes = world.Template.ConnectionsCreated;

        switch (fault)
        {
            case RouteFault.Null:
                world.Routes.Replace(stranger, null!);
                break;
            case RouteFault.AnotherDialect:
                world.Routes.Replace(
                    stranger,
                    new DatabaseProvider(
                        new QuotingDialect(name => name),
                        Binder,
                        new ScriptedDataSource(faulty)
                    )
                );

                break;
            case RouteFault.AnotherBinder:
                world.Routes.Replace(
                    stranger,
                    new DatabaseProvider(
                        PostgreSqlDialect.Instance,
                        new NoopBinder(),
                        new ScriptedDataSource(faulty)
                    )
                );

                break;
        }

        await Assert
            .That(() => factory.OpenSession(stranger))
            .ThrowsExactly<InvalidOperationException>();

        // Neither the faulty route nor the template was touched: not even a capability probe.
        await Assert.That(faulty.ConnectionsCreated).IsEqualTo(0);
        await Assert.That(world.Template.ConnectionsCreated).IsEqualTo(templateProbes);
        await Assert.That(world.Template.Events).IsEqualTo("");
        await Assert.That(world.A.Events + world.B.Events).IsEqualTo("");
    }

    [Test]
    public async Task TheRouteDecidesBatchingAndFailureClassification()
    {
        var world = new RoutedWorld();
        var classifier = new CountingClassifier();
        var perCommand = TenantIdentifier.From(Guid.NewGuid());
        var perCommandDriver = new ScriptedDriver { SupportsBatches = true };

        world.Routes.Replace(
            perCommand,
            world.TemplateProvider with
            {
                DataSource = new ScriptedDataSource(perCommandDriver),
                WriteBatching = WriteBatching.None,
                FailureClassifier = classifier,
            }
        );

        var factory = world.ColumnFactory();

        using (var batched = factory.OpenSession(TenantA))
        {
            batched.Add(new TenantWidget(1, default, "one"));
            batched.Add(new TenantWidget(2, default, "two"));
            batched.Flush();
        }

        using (var statements = factory.OpenSession(perCommand))
        {
            statements.Add(new TenantWidget(1, default, "one"));
            statements.Add(new TenantWidget(2, default, "two"));
            statements.Flush();
        }

        // Route A batches atomically as its provider says; the other route sends one command per
        // write inside a transaction, though the template (and the shared catalog) batch.
        await Assert.That(world.A.Events).IsEqualTo("open,execute");

        await Assert
            .That(perCommandDriver.Events)
            .IsEqualTo("open,begin,execute-in-transaction,execute-in-transaction");

        perCommandDriver.FailsExecute = true;

        using var failing = factory.OpenSession(perCommand);

        failing.Add(new TenantWidget(3, default, "three"));

        await Assert.That(() => failing.Flush()).Throws<Exception>();
        await Assert.That(classifier.Calls).IsEqualTo(1);
    }

    [Test]
    public async Task CapabilityIsProbedOncePerRouteAcrossConcurrentAndRepeatedOpenings()
    {
        var world = new RoutedWorld();
        var factory = world.ColumnFactory();

        Parallel.For(0, 64, index =>
        {
            using var session = factory.OpenSession(index % 2 == 0 ? TenantA : TenantB);
        });

        for (var index = 0; index < 100; index++)
        {
            using var session = factory.OpenSession(TenantA);
        }

        // One unopened probe connection per route provider; no session opened or probed again.
        await Assert.That(world.A.ConnectionsCreated).IsEqualTo(1);
        await Assert.That(world.B.ConnectionsCreated).IsEqualTo(1);
        await Assert.That(world.A.Events + world.B.Events + world.Template.Events).IsEqualTo("");
    }

    [Test]
    public async Task ARouteProviderIsNotRetainedAfterItsSessionsAndRegistryAreGone()
    {
        var world = new RoutedWorld();
        var factory = world.ColumnFactory();
        var route = OpenOnATransientRoute(factory, world.Routes);

        for (var attempt = 0; attempt < 10 && route.IsAlive; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        await Assert.That(route.IsAlive).IsFalse();
        GC.KeepAlive(factory);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference OpenOnATransientRoute(
        SessionFactory factory,
        CountingRoutes routes
    )
    {
        var tenant = TenantIdentifier.From(Guid.NewGuid());

        var provider = new DatabaseProvider(
            PostgreSqlDialect.Instance,
            Binder,
            new ScriptedDataSource(new ScriptedDriver { SupportsBatches = true })
        );

        routes.Replace(tenant, provider);

        using (factory.OpenSession(tenant)) { }

        routes.Remove(tenant);

        return new WeakReference(provider);
    }

    private static DataTableReader Row(Guid tenant)
    {
        var table = new DataTable();

        table.Columns.Add("id", typeof(int));
        table.Columns.Add("tenant_id", typeof(Guid));
        table.Columns.Add("name", typeof(string));
        table.Rows.Add(1, tenant, "loaded");

        return table.CreateDataReader();
    }

    private static DataTableReader WidgetRow()
    {
        var table = new DataTable();

        table.Columns.Add("id", typeof(string));
        table.Columns.Add("name", typeof(string));
        table.Rows.Add("w", "loaded");

        return table.CreateDataReader();
    }

    public enum RouteFault
    {
        Unknown,
        Null,
        AnotherDialect,
        AnotherBinder,
    }

    /// <summary>A template and two routes, each over a driver of its own.</summary>
    private sealed class RoutedWorld
    {
        public RoutedWorld()
        {
            TemplateProvider = ProviderOver(Template);
            ProviderA = ProviderOver(A);
            ProviderB = ProviderOver(B);

            Routes = new CountingRoutes(
                new Dictionary<TenantIdentifier, DatabaseProvider>
                {
                    [TenantA] = ProviderA,
                    [TenantB] = ProviderB,
                }
            );
        }

        public ScriptedDriver Template { get; } = new() { SupportsBatches = true };

        public ScriptedDriver A { get; } = new() { SupportsBatches = true };

        public ScriptedDriver B { get; } = new() { SupportsBatches = true };

        public DatabaseProvider TemplateProvider { get; }

        public DatabaseProvider ProviderA { get; }

        public DatabaseProvider ProviderB { get; }

        public CountingRoutes Routes { get; }

        public SessionFactory ColumnFactory() =>
            SessionFactory.Create(
                TemplateProvider,
                catalog =>
                    catalog.Add<TenantWidgetPersistence, TenantWidget, int, TenantWidgetSnapshot>(),
                TenantIsolation.Database(Routes)
            );

        private static DatabaseProvider ProviderOver(ScriptedDriver driver) =>
            new(PostgreSqlDialect.Instance, Binder, new ScriptedDataSource(driver))
            {
                WriteBatching = WriteBatching.Atomic,
            };
    }

    /// <summary>A mutable registry that counts how often a route is asked for.</summary>
    private sealed class CountingRoutes(Dictionary<TenantIdentifier, DatabaseProvider> routes)
        : IMultiTenancyConnectionProvider
    {
        private readonly Lock _sync = new();
        private int _resolutions;

        public int Resolutions => _resolutions;

        public DatabaseProvider ResolveProvider(TenantIdentifier tenant)
        {
            lock (_sync)
            {
                _resolutions++;

                return routes.TryGetValue(tenant, out var provider)
                    ? provider
                    : throw new InvalidOperationException("No route is registered for the tenant.");
            }
        }

        public void Replace(TenantIdentifier tenant, DatabaseProvider provider)
        {
            lock (_sync)
            {
                routes[tenant] = provider;
            }
        }

        public void Remove(TenantIdentifier tenant)
        {
            lock (_sync)
            {
                routes.Remove(tenant);
            }
        }
    }

    private sealed class CountingClassifier : IFailureClassifier
    {
        public int Calls { get; private set; }

        public bool IsServerError(Exception failure)
        {
            Calls++;

            return true;
        }
    }
}
