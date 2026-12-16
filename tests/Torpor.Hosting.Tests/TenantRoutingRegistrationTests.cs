using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Torpor.Npgsql;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql.Providers;

namespace Torpor.Hosting.Tests;

/// <summary>
/// Database routing composed through AddTorpor (ADR-0013, Decision 9). No server listens on the
/// data sources here: anything that opened a tenant database would fail the test.
/// </summary>
public sealed class TenantRoutingRegistrationTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task EachScopeResolvesItsTenantAndRouteOnce(bool routesFromServices)
    {
        await using var template = Source();
        await using var routeA = Source();
        await using var routeB = Source();
        var a = TenantIdentifier.From(Guid.NewGuid());
        var b = TenantIdentifier.From(Guid.NewGuid());

        var routes = new CountingRoutes(
            new() { [a] = NpgsqlProvider.Create(routeA), [b] = NpgsqlProvider.Create(routeB) }
        );

        var services = new ServiceCollection();

        services.AddScoped<AuthorizedTenant>();
        services.AddScoped<ITenantResolver>(scope => scope.GetRequiredService<AuthorizedTenant>());
        services.AddSingleton(routes);

        services.AddTorpor(NpgsqlProvider.Create(template), TorporMappings.AddTo, options =>
            Route(options, routes, routesFromServices)
        );

        await using var provider = services.BuildServiceProvider(validateScopes: true);

        foreach (var tenant in new[] { a, b, a })
        {
            await using var scope = provider.CreateAsyncScope();
            var authorized = scope.ServiceProvider.GetRequiredService<AuthorizedTenant>();

            authorized.Tenant = tenant;

            var session = scope.ServiceProvider.GetRequiredService<ISession>();

            await Assert.That(session.TenantIdentifier).IsEqualTo(tenant);

            await Assert
                .That(scope.ServiceProvider.GetRequiredService<ISession>())
                .IsSameReferenceAs(session);

            await Assert.That(authorized.Calls).IsEqualTo(1);
        }

        await Assert.That(routes.Resolved).IsEquivalentTo(new[] { a, b, a });

        await Assert
            .That(provider.GetRequiredService<SessionFactory>().Provider.DataSource)
            .IsSameReferenceAs(template);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task StartupValidatesTheStrategyWithoutResolvingARouteOrATenant(
        bool routesFromServices
    )
    {
        await using var template = Source();
        var routes = new CountingRoutes([]);
        var services = new ServiceCollection();

        services.AddScoped<ITenantResolver>(_ =>
            throw new InvalidOperationException("startup must not resolve a tenant")
        );

        services.AddTorpor(
            NpgsqlProvider.Create(template),
            _ => { },
            options => Route(options, routes, routesFromServices)
        );

        await using var provider = services.BuildServiceProvider(validateScopes: true);

        foreach (var service in provider.GetServices<IHostedService>())
        {
            await ((IHostedLifecycleService)service).StartingAsync(CancellationToken.None);
        }

        var factory = provider.GetRequiredService<SessionFactory>();

        await Assert.That(factory.RequiresTenant).IsTrue();
        await Assert.That(routes.Resolved).IsEmpty();
        await Assert.That(() => factory.OpenSession()).ThrowsExactly<InvalidOperationException>();
    }

    [Test]
    public async Task DatabaseRoutingRequiresAScopedTenantResolver()
    {
        await using var template = Source();
        var services = new ServiceCollection();

        services.AddTorpor(
            NpgsqlProvider.Create(template),
            _ => { },
            options => options.TenantIsolation = TenantIsolation.Database(new CountingRoutes([]))
        );

        await using var provider = services.BuildServiceProvider();

        await Assert
            .That(() => provider.GetRequiredService<SessionFactory>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("ITenantResolver");
    }

    [Test]
    public async Task ATenantWithoutARouteFailsTheScopeWithoutFallback()
    {
        await using var template = Source();
        var routes = new CountingRoutes([]);
        var services = new ServiceCollection();

        services.AddScoped<AuthorizedTenant>();
        services.AddScoped<ITenantResolver>(scope => scope.GetRequiredService<AuthorizedTenant>());

        services.AddTorpor(
            NpgsqlProvider.Create(template),
            _ => { },
            options => options.TenantIsolation = TenantIsolation.Database(routes)
        );

        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        scope.ServiceProvider.GetRequiredService<AuthorizedTenant>().Tenant = TenantIdentifier.From(
            Guid.NewGuid()
        );

        await Assert
            .That(() => scope.ServiceProvider.GetRequiredService<ISession>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("No route");

        await Assert.That(routes.Resolved.Count).IsEqualTo(1);
    }

    [Test]
    public async Task RegisteredResolverReturningNullFailsBeforeResolvingARoute()
    {
        await using var template = Source();
        var routes = new CountingRoutes([]);
        var services = new ServiceCollection();

        services.AddScoped<ITenantResolver>(_ => null!);

        services.AddTorpor(
            NpgsqlProvider.Create(template),
            _ => { },
            options => options.TenantIsolation = TenantIsolation.Database(routes)
        );

        await using var provider = services.BuildServiceProvider(validateScopes: true);

        await Assert.That(provider.GetRequiredService<SessionFactory>().RequiresTenant).IsTrue();

        await using var scope = provider.CreateAsyncScope();

        await Assert
            .That(() => scope.ServiceProvider.GetRequiredService<ISession>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("Tenant-enabled AddTorpor requires a scoped ITenantResolver");

        await Assert.That(routes.Resolved).IsEmpty();
    }

    [Test]
    public async Task MissingTenantFailsBeforeRoutingAndTheSameScopeRecoversOnceSet()
    {
        await using var template = Source();
        await using var route = Source();
        var tenant = TenantIdentifier.From(Guid.NewGuid());
        var routes = new CountingRoutes(new() { [tenant] = NpgsqlProvider.Create(route) });
        var services = new ServiceCollection();

        services.AddScoped<AuthorizedTenant>();
        services.AddScoped<ITenantResolver>(scope => scope.GetRequiredService<AuthorizedTenant>());

        services.AddTorpor(
            NpgsqlProvider.Create(template),
            _ => { },
            options => options.TenantIsolation = TenantIsolation.Database(routes)
        );

        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();
        var authorized = scope.ServiceProvider.GetRequiredService<AuthorizedTenant>();

        await Assert
            .That(() => scope.ServiceProvider.GetRequiredService<ISession>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("valid tenant");

        await Assert.That(authorized.Calls).IsEqualTo(1);
        await Assert.That(routes.Resolved).IsEmpty();

        authorized.Tenant = tenant;

        var session = scope.ServiceProvider.GetRequiredService<ISession>();
        var repeated = scope.ServiceProvider.GetRequiredService<ISession>();

        await Assert.That(session.TenantIdentifier).IsEqualTo(tenant);
        await Assert.That(repeated).IsSameReferenceAs(session);
        await Assert.That(authorized.Calls).IsEqualTo(2);
        await Assert.That(routes.Resolved).IsEquivalentTo(new[] { tenant });
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ASessionAndAStatelessSessionShareTheTenantAndEachOpeningResolvesItsRoute(
        bool statelessFirst
    )
    {
        // The route belongs to the factory, which resolves it once for every session it opens: the
        // scope's holder shares the tenant, so both openings ask the registry about the same one.
        await using var template = Source();
        await using var route = Source();
        var tenant = TenantIdentifier.From(Guid.NewGuid());
        var routes = new CountingRoutes(new() { [tenant] = NpgsqlProvider.Create(route) });
        var services = new ServiceCollection();

        services.AddScoped<AuthorizedTenant>();
        services.AddScoped<ITenantResolver>(scope => scope.GetRequiredService<AuthorizedTenant>());

        services.AddTorpor(
            NpgsqlProvider.Create(template),
            _ => { },
            options => options.TenantIsolation = TenantIsolation.Database(routes)
        );

        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();
        var authorized = scope.ServiceProvider.GetRequiredService<AuthorizedTenant>();

        authorized.Tenant = tenant;

        var (session, stateless) = OpenBoth(scope.ServiceProvider, statelessFirst);

        await Assert.That(session.TenantIdentifier).IsEqualTo(tenant);
        await Assert.That(stateless.TenantIdentifier).IsEqualTo(tenant);
        await Assert.That(authorized.Calls).IsEqualTo(1);
        await Assert.That(routes.Resolved).IsEquivalentTo(new[] { tenant, tenant });
    }

    [Test]
    public async Task EachScopeResolvesItsTenantAndRouteOnceForTheStatelessSession()
    {
        await using var template = Source();
        await using var routeA = Source();
        await using var routeB = Source();
        var a = TenantIdentifier.From(Guid.NewGuid());
        var b = TenantIdentifier.From(Guid.NewGuid());

        var routes = new CountingRoutes(
            new() { [a] = NpgsqlProvider.Create(routeA), [b] = NpgsqlProvider.Create(routeB) }
        );

        var services = new ServiceCollection();

        services.AddScoped<AuthorizedTenant>();
        services.AddScoped<ITenantResolver>(scope => scope.GetRequiredService<AuthorizedTenant>());

        services.AddTorpor(
            NpgsqlProvider.Create(template),
            _ => { },
            options => options.TenantIsolation = TenantIsolation.Database(routes)
        );

        await using var provider = services.BuildServiceProvider(validateScopes: true);

        foreach (var tenant in new[] { a, b, a })
        {
            await using var scope = provider.CreateAsyncScope();
            var authorized = scope.ServiceProvider.GetRequiredService<AuthorizedTenant>();

            authorized.Tenant = tenant;

            var session = scope.ServiceProvider.GetRequiredService<IStatelessSession>();

            await Assert.That(session.TenantIdentifier).IsEqualTo(tenant);

            await Assert
                .That(scope.ServiceProvider.GetRequiredService<IStatelessSession>())
                .IsSameReferenceAs(session);

            await Assert.That(authorized.Calls).IsEqualTo(1);
        }

        await Assert.That(routes.Resolved).IsEquivalentTo(new[] { a, b, a });
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AMissingTenantFailsBeforeRoutingAndEitherSessionTypeRecoversOnceSet(
        bool statelessFails
    )
    {
        await using var template = Source();
        await using var route = Source();
        var tenant = TenantIdentifier.From(Guid.NewGuid());
        var routes = new CountingRoutes(new() { [tenant] = NpgsqlProvider.Create(route) });
        var services = new ServiceCollection();

        services.AddScoped<AuthorizedTenant>();
        services.AddScoped<ITenantResolver>(scope => scope.GetRequiredService<AuthorizedTenant>());

        services.AddTorpor(
            NpgsqlProvider.Create(template),
            _ => { },
            options => options.TenantIsolation = TenantIsolation.Database(routes)
        );

        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();
        var authorized = scope.ServiceProvider.GetRequiredService<AuthorizedTenant>();

        await Assert
            .That(() => OpenOne(scope.ServiceProvider, statelessFails))
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("valid tenant");

        await Assert.That(authorized.Calls).IsEqualTo(1);
        await Assert.That(routes.Resolved).IsEmpty();

        authorized.Tenant = tenant;

        var recovered = OpenOne(scope.ServiceProvider, !statelessFails);
        var other = OpenOne(scope.ServiceProvider, statelessFails);

        await Assert.That(recovered).IsEqualTo(tenant);
        await Assert.That(other).IsEqualTo(tenant);
        await Assert.That(authorized.Calls).IsEqualTo(2);
        await Assert.That(routes.Resolved).IsEquivalentTo(new[] { tenant, tenant });
    }

    [Test]
    public async Task ATenantWithoutARouteFailsBothSessionsAndKeepsTheTenantOfTheScope()
    {
        // The holder keeps the valid tenant it resolved, and nothing of the route failure: each
        // opening asks the registry again, so a route registered later is found without asking the
        // resolver a second time.
        await using var template = Source();
        await using var route = Source();
        var tenant = TenantIdentifier.From(Guid.NewGuid());
        var table = new Dictionary<TenantIdentifier, DatabaseProvider>();
        var routes = new CountingRoutes(table);
        var services = new ServiceCollection();

        services.AddScoped<AuthorizedTenant>();
        services.AddScoped<ITenantResolver>(scope => scope.GetRequiredService<AuthorizedTenant>());

        services.AddTorpor(
            NpgsqlProvider.Create(template),
            _ => { },
            options => options.TenantIsolation = TenantIsolation.Database(routes)
        );

        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();
        var authorized = scope.ServiceProvider.GetRequiredService<AuthorizedTenant>();

        authorized.Tenant = tenant;

        await Assert
            .That(() => scope.ServiceProvider.GetRequiredService<ISession>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("No route");

        await Assert
            .That(() => scope.ServiceProvider.GetRequiredService<IStatelessSession>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("No route");

        await Assert.That(authorized.Calls).IsEqualTo(1);
        await Assert.That(routes.Resolved).IsEquivalentTo(new[] { tenant, tenant });

        table[tenant] = NpgsqlProvider.Create(route);

        await Assert
            .That(scope.ServiceProvider.GetRequiredService<IStatelessSession>().TenantIdentifier)
            .IsEqualTo(tenant);
        await Assert
            .That(scope.ServiceProvider.GetRequiredService<ISession>().TenantIdentifier)
            .IsEqualTo(tenant);
        await Assert.That(authorized.Calls).IsEqualTo(1);
    }

    [Test]
    public async Task AStatelessRegisteredResolverReturningNullFailsBeforeResolvingARoute()
    {
        await using var template = Source();
        var routes = new CountingRoutes([]);
        var services = new ServiceCollection();

        services.AddScoped<ITenantResolver>(_ => null!);

        services.AddTorpor(
            NpgsqlProvider.Create(template),
            _ => { },
            options => options.TenantIsolation = TenantIsolation.Database(routes)
        );

        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();

        await Assert
            .That(() => scope.ServiceProvider.GetRequiredService<IStatelessSession>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("Tenant-enabled AddTorpor requires a scoped ITenantResolver");

        await Assert.That(routes.Resolved).IsEmpty();
    }

    [Test]
    public async Task AStatelessRootResolutionIsRefusedEvenWithScopeValidationOff()
    {
        await using var template = Source();
        var routes = new CountingRoutes([]);
        var services = new ServiceCollection();

        services.AddScoped<ITenantResolver, AuthorizedTenant>();

        services.AddTorpor(
            NpgsqlProvider.Create(template),
            _ => { },
            options =>
            {
                options.ValidateScopes = false;
                options.TenantIsolation = TenantIsolation.Database(routes);
            }
        );

        await using var provider = services.BuildServiceProvider();

        await Assert
            .That(() => provider.GetRequiredService<IStatelessSession>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("root provider");

        await Assert.That(routes.Resolved).IsEmpty();
    }

    [Test]
    public async Task AGlobalStatelessSessionUsesTheTemplateWithoutATenantOrARoute()
    {
        await using var template = Source();
        var routes = new CountingRoutes([]);
        var services = new ServiceCollection();

        services.AddScoped<ITenantResolver>(_ =>
            throw new InvalidOperationException("global opening must not resolve a tenant")
        );

        services.AddTorpor(
            NpgsqlProvider.Create(template),
            _ => { },
            options => options.TenantIsolation = TenantIsolation.Database(routes)
        );

        await using var provider = services.BuildServiceProvider();

        await using var global = provider
            .GetRequiredService<SessionFactory>()
            .OpenStatelessSession(TenantScope.Global);

        await Assert.That(global.TenantIdentifier).IsNull();
        await Assert.That(routes.Resolved).IsEmpty();
    }

    [Test]
    public async Task RootResolutionIsRefusedEvenWithScopeValidationOff()
    {
        await using var template = Source();
        var routes = new CountingRoutes([]);
        var services = new ServiceCollection();

        services.AddScoped<ITenantResolver, AuthorizedTenant>();

        services.AddTorpor(
            NpgsqlProvider.Create(template),
            _ => { },
            options =>
            {
                options.ValidateScopes = false;
                options.TenantIsolation = TenantIsolation.Database(routes);
            }
        );

        await using var provider = services.BuildServiceProvider();

        await Assert
            .That(() => provider.GetRequiredService<ISession>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("scope");

        await Assert.That(routes.Resolved).IsEmpty();
    }

    [Test]
    public async Task AGlobalSessionUsesTheTemplateWithoutATenantOrARoute()
    {
        await using var template = Source();
        var routes = new CountingRoutes([]);
        var services = new ServiceCollection();

        services.AddScoped<ITenantResolver>(_ =>
            throw new InvalidOperationException("global opening must not resolve a tenant")
        );

        services.AddTorpor(
            NpgsqlProvider.Create(template),
            _ => { },
            options => options.TenantIsolation = TenantIsolation.Database(routes)
        );

        await using var provider = services.BuildServiceProvider();

        await using var global = provider
            .GetRequiredService<SessionFactory>()
            .OpenSession(TenantScope.Global);

        await Assert.That(global.TenantIdentifier).IsNull();
        await Assert.That(routes.Resolved).IsEmpty();
    }

    [Test]
    [Arguments(ScopedCapture.Direct)]
    [Arguments(ScopedCapture.Enumerable)]
    [Arguments(ScopedCapture.ThroughTheServiceProvider)]
    [Arguments(ScopedCapture.ThroughTheKeyedServiceProvider)]
    [Arguments(ScopedCapture.ThroughAScope)]
    [Arguments(ScopedCapture.Session)]
    [Arguments(ScopedCapture.Sessions)]
    [Arguments(ScopedCapture.StatelessSession)]
    [Arguments(ScopedCapture.StatelessSessions)]
    public async Task TheConnectionProviderFactoryCannotCaptureScopedTenancy(ScopedCapture capture)
    {
        await using var template = Source();
        var services = new ServiceCollection();

        services.AddScoped<ITenantResolver, AuthorizedTenant>();

        services.AddTorpor(
            NpgsqlProvider.Create(template),
            _ => { },
            options =>
                options.TenantConnectionProvider = root => new CapturingRoutes(
                    Capture(root, capture)
                )
        );

        // Without scope validation the container itself would hand a root-scoped resolver over.
        await using var provider = services.BuildServiceProvider(validateScopes: false);

        await Assert
            .That(() => provider.GetRequiredService<SessionFactory>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("belongs to a scope");
    }

    [Test]
    public async Task TheConnectionProviderFactoryMustProduceRoutes()
    {
        await using var template = Source();
        var services = new ServiceCollection();

        services.AddScoped<ITenantResolver, AuthorizedTenant>();

        services.AddTorpor(
            NpgsqlProvider.Create(template),
            _ => { },
            options => options.TenantConnectionProvider = _ => null!
        );

        await using var provider = services.BuildServiceProvider();

        await Assert
            .That(() => provider.GetRequiredService<SessionFactory>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("TenantConnectionProvider");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AConnectionProviderFactoryAndAnExplicitIsolationAreAmbiguous(bool database)
    {
        await using var template = Source();
        var services = new ServiceCollection();

        await Assert
            .That(() =>
                services.AddTorpor(
                    NpgsqlProvider.Create(template),
                    _ => { },
                    options =>
                    {
                        options.TenantIsolation = database
                            ? TenantIsolation.Database(new CountingRoutes([]))
                            : TenantIsolation.Column;

                        options.TenantConnectionProvider = _ => new CountingRoutes([]);
                    }
                )
            )
            .ThrowsExactly<ArgumentException>();
    }

    public enum ScopedCapture
    {
        Direct,
        Enumerable,
        ThroughTheServiceProvider,
        ThroughTheKeyedServiceProvider,
        ThroughAScope,
        Session,
        Sessions,
        StatelessSession,
        StatelessSessions,
    }

    private static object Capture(IServiceProvider root, ScopedCapture capture) =>
        capture switch
        {
            ScopedCapture.Direct => root.GetRequiredService<ITenantResolver>(),
            ScopedCapture.Enumerable => root.GetServices<ITenantResolver>(),
            ScopedCapture.ThroughTheServiceProvider => root.GetRequiredService<IServiceProvider>()
                .GetRequiredService<ITenantResolver>(),
            ScopedCapture.ThroughTheKeyedServiceProvider =>
                root.GetRequiredKeyedService<IServiceProvider>(KeyedService.AnyKey)
                    .GetRequiredService<ITenantResolver>(),
            ScopedCapture.ThroughAScope => root.CreateScope()
                .ServiceProvider.GetRequiredService<ITenantResolver>(),
            ScopedCapture.Session => root.GetRequiredService<ISession>(),
            ScopedCapture.Sessions => root.GetServices<ISession>(),
            ScopedCapture.StatelessSession => root.GetRequiredService<IStatelessSession>(),
            _ => root.GetServices<IStatelessSession>(),
        };

    private static void Route(TorporOptions options, CountingRoutes routes, bool fromServices)
    {
        if (fromServices)
        {
            options.TenantConnectionProvider = root => root.GetService<CountingRoutes>() ?? routes;
        }
        else
        {
            options.TenantIsolation = TenantIsolation.Database(routes);
        }
    }

    private static (ISession Session, IStatelessSession Stateless) OpenBoth(
        IServiceProvider scope,
        bool statelessFirst
    )
    {
        if (statelessFirst)
        {
            var stateless = scope.GetRequiredService<IStatelessSession>();

            return (scope.GetRequiredService<ISession>(), stateless);
        }

        var session = scope.GetRequiredService<ISession>();

        return (session, scope.GetRequiredService<IStatelessSession>());
    }

    private static TenantIdentifier? OpenOne(IServiceProvider scope, bool stateless) =>
        stateless
            ? scope.GetRequiredService<IStatelessSession>().TenantIdentifier
            : scope.GetRequiredService<ISession>().TenantIdentifier;

    private static NpgsqlDataSource Source() =>
        new NpgsqlSlimDataSourceBuilder("Host=localhost").Build();

    private sealed class AuthorizedTenant : ITenantResolver
    {
        public TenantIdentifier Tenant { get; set; }

        public int Calls { get; private set; }

        public TenantIdentifier ResolveTenant()
        {
            Calls++;

            return Tenant;
        }
    }

    private sealed class CountingRoutes(Dictionary<TenantIdentifier, DatabaseProvider> routes)
        : IMultiTenancyConnectionProvider
    {
        public List<TenantIdentifier> Resolved { get; } = [];

        public DatabaseProvider ResolveProvider(TenantIdentifier tenant)
        {
            Resolved.Add(tenant);

            return routes.TryGetValue(tenant, out var provider)
                ? provider
                : throw new InvalidOperationException("No route is registered for the tenant.");
        }
    }

    private sealed class CapturingRoutes(object resolver) : IMultiTenancyConnectionProvider
    {
        public DatabaseProvider ResolveProvider(TenantIdentifier tenant) =>
            throw new InvalidOperationException($"Captured {resolver}.");
    }
}
