using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Torpor.Npgsql;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql.Providers;

namespace Torpor.Hosting.Tests;

/// <summary>
/// The tenant resolver factory on TorporOptions (ADR-0013, Decision 9): the one way to choose the
/// resolver that does not depend on descriptor order. No server listens on the data sources.
/// </summary>
public sealed class TenantResolverFactoryTests
{
    [Test]
    public async Task FactoryResolvesOneTenantPerScopeFromTheScopedProvider()
    {
        await using var source = Source();
        var services = new ServiceCollection();
        var seen = new List<IServiceProvider>();

        services.AddScoped<FixedTenant>();

        services.AddTorpor(NpgsqlProvider.Create(source), TorporMappings.AddTo, options =>
            options.TenantResolver = scope =>
            {
                seen.Add(scope);

                return scope.GetRequiredService<FixedTenant>();
            }
        );

        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var first = provider.CreateAsyncScope();
        await using var second = provider.CreateAsyncScope();

        var firstSession = first.ServiceProvider.GetRequiredService<ISession>();
        var repeated = first.ServiceProvider.GetRequiredService<ISession>();
        var secondSession = second.ServiceProvider.GetRequiredService<ISession>();

        await Assert.That(repeated).IsSameReferenceAs(firstSession);
        await Assert
            .That(secondSession.TenantIdentifier)
            .IsNotEqualTo(firstSession.TenantIdentifier);
        await Assert.That(seen.Count).IsEqualTo(2);
        await Assert.That(seen[0]).IsSameReferenceAs(first.ServiceProvider);
        await Assert.That(seen[1]).IsSameReferenceAs(second.ServiceProvider);
        await Assert
            .That(firstSession.TenantIdentifier)
            .IsEqualTo(first.ServiceProvider.GetRequiredService<FixedTenant>().Tenant);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task OptionsOverrideAfterAddTorporReplacesTheResolver(bool postConfigure)
    {
        await using var source = Source();
        var services = new ServiceCollection();
        var application = new FixedTenant();
        var replacement = new FixedTenant();

        services.AddTorpor(NpgsqlProvider.Create(source), TorporMappings.AddTo, options =>
            options.TenantResolver = _ => application
        );

        if (postConfigure)
        {
            services.PostConfigure<TorporOptions>(options =>
                options.TenantResolver = _ => replacement
            );
        }
        else
        {
            services.Configure<TorporOptions>(options => options.TenantResolver = _ => replacement);
        }

        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();

        var session = scope.ServiceProvider.GetRequiredService<ISession>();

        await Assert.That(session.TenantIdentifier).IsEqualTo(replacement.Tenant);
        await Assert.That(application.Calls).IsEqualTo(0);
    }

    [Test]
    public async Task OptionsOverrideAfterAddTorporCanSupplyTheOnlyResolver()
    {
        await using var source = Source();
        var services = new ServiceCollection();
        var replacement = new FixedTenant();

        services.AddTorpor(NpgsqlProvider.Create(source), TorporMappings.AddTo);
        services.PostConfigure<TorporOptions>(options => options.TenantResolver = _ => replacement);

        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();

        await Assert
            .That(scope.ServiceProvider.GetRequiredService<ISession>().TenantIdentifier)
            .IsEqualTo(replacement.Tenant);
    }

    [Test]
    public async Task FactoryAndARegisteredResolverAreRefusedAtAddTorpor()
    {
        await using var source = Source();
        var services = new ServiceCollection();

        services.AddScoped<ITenantResolver>(_ => new FixedTenant());

        await Assert
            .That(() =>
                services.AddTorpor(NpgsqlProvider.Create(source), TorporMappings.AddTo, options =>
                    options.TenantResolver = _ => new FixedTenant()
                )
            )
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("TorporOptions.TenantResolver")
            .And.WithMessageContaining("ITenantResolver registration");
    }

    [Test]
    public async Task FactoryOverrideAndAResolverRegisteredBeforeAddTorporAreRefusedAtFactoryCreation()
    {
        await using var source = Source();
        var services = new ServiceCollection();
        var registered = new FixedTenant();

        services.AddScoped<ITenantResolver>(_ => registered);
        services.AddTorpor(NpgsqlProvider.Create(source), TorporMappings.AddTo);
        services.PostConfigure<TorporOptions>(options =>
            options.TenantResolver = _ => new FixedTenant()
        );

        await using var provider = services.BuildServiceProvider();

        await Assert
            .That(() => provider.GetRequiredService<SessionFactory>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("TorporOptions.TenantResolver")
            .And.WithMessageContaining("ITenantResolver registration");
        await Assert.That(registered.Calls).IsEqualTo(0);
    }

    [Test]
    public async Task ResolverRegisteredAfterAddTorporDoesNotAffectTheFactory()
    {
        await using var source = Source();
        var services = new ServiceCollection();
        var chosen = new FixedTenant();
        var unrelated = new FixedTenant();

        services.AddTorpor(NpgsqlProvider.Create(source), TorporMappings.AddTo, options =>
            options.TenantResolver = _ => chosen
        );
        services.AddScoped<ITenantResolver>(_ => unrelated);

        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();

        await Assert
            .That(scope.ServiceProvider.GetRequiredService<ISession>().TenantIdentifier)
            .IsEqualTo(chosen.Tenant);
        await Assert.That(unrelated.Calls).IsEqualTo(0);
    }

    [Test]
    public async Task FactoryReturningNullOrAnInvalidTenantFailsClosed()
    {
        await using var source = Source();

        foreach (
            Func<IServiceProvider, ITenantResolver?> factory in new[]
            {
                (Func<IServiceProvider, ITenantResolver?>)(_ => null),
                _ => new MissingTenant(),
            }
        )
        {
            var services = new ServiceCollection();

            services.AddTorpor(NpgsqlProvider.Create(source), TorporMappings.AddTo, options =>
                options.TenantResolver = factory!
            );

            await using var provider = services.BuildServiceProvider(validateScopes: true);
            await using var scope = provider.CreateAsyncScope();

            await Assert
                .That(() => scope.ServiceProvider.GetRequiredService<ISession>())
                .ThrowsExactly<InvalidOperationException>()
                .WithMessageContaining("valid tenant");
        }
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ScopeRecoversWhenTenantIsSetAfterAFailedResolution(bool databaseRouting)
    {
        await using var template = Source();
        await using var route = Source();
        var routes = new RecordingRoutes(NpgsqlProvider.Create(route));
        var services = new ServiceCollection();

        services.AddScoped(_ => new FixedTenant { Tenant = default });

        services.AddTorpor(
            NpgsqlProvider.Create(template),
            databaseRouting ? _ => { } : TorporMappings.AddTo,
            options =>
            {
                if (databaseRouting)
                {
                    options.TenantIsolation = TenantIsolation.Database(routes);
                }

                options.TenantResolver = scope => scope.GetRequiredService<FixedTenant>();
            }
        );

        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();
        var resolver = scope.ServiceProvider.GetRequiredService<FixedTenant>();

        await Assert
            .That(() => scope.ServiceProvider.GetRequiredService<ISession>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("valid tenant");

        await Assert.That(resolver.Calls).IsEqualTo(1);
        await Assert.That(routes.Resolved).IsEmpty();

        var tenant = TenantIdentifier.From(Guid.NewGuid());
        resolver.Tenant = tenant;

        var session = scope.ServiceProvider.GetRequiredService<ISession>();
        var repeated = scope.ServiceProvider.GetRequiredService<ISession>();

        await Assert.That(session.TenantIdentifier).IsEqualTo(tenant);
        await Assert.That(repeated).IsSameReferenceAs(session);
        await Assert.That(resolver.Calls).IsEqualTo(2);

        if (databaseRouting)
        {
            await Assert.That(routes.Resolved).IsEquivalentTo(new[] { tenant });
        }
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task RootResolutionIsRefusedWithoutCallingTheFactory(bool validateScopes)
    {
        await using var source = Source();
        var services = new ServiceCollection();
        var calls = 0;

        services.AddTorpor(NpgsqlProvider.Create(source), TorporMappings.AddTo, options =>
        {
            options.ValidateScopes = validateScopes;
            options.TenantResolver = _ =>
            {
                calls++;

                return new FixedTenant();
            };
        });

        await using var provider = services.BuildServiceProvider();

        await Assert
            .That(() => provider.GetRequiredService<ISession>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("root provider");
        await Assert.That(calls).IsEqualTo(0);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task TheFactoryIsCalledOncePerScopeForBothSessionTypes(bool statelessFirst)
    {
        await using var source = Source();
        var services = new ServiceCollection();
        var seen = new List<IServiceProvider>();

        services.AddScoped<FixedTenant>();

        services.AddTorpor(NpgsqlProvider.Create(source), TorporMappings.AddTo, options =>
            options.TenantResolver = scope =>
            {
                seen.Add(scope);

                return scope.GetRequiredService<FixedTenant>();
            }
        );

        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var first = provider.CreateAsyncScope();
        await using var second = provider.CreateAsyncScope();

        var firstTenants = BothTenants(first.ServiceProvider, statelessFirst);
        var secondTenants = BothTenants(second.ServiceProvider, statelessFirst);

        await Assert.That(firstTenants.Session).IsEqualTo(firstTenants.Stateless);
        await Assert.That(secondTenants.Session).IsEqualTo(secondTenants.Stateless);
        await Assert.That(secondTenants.Session).IsNotEqualTo(firstTenants.Session);
        await Assert.That(seen.Count).IsEqualTo(2);
        await Assert.That(seen[0]).IsSameReferenceAs(first.ServiceProvider);
        await Assert.That(seen[1]).IsSameReferenceAs(second.ServiceProvider);
    }

    [Test]
    public async Task AStatelessScopeRecoversWhenTheFactoryTenantIsSetAfterAFailedResolution()
    {
        await using var source = Source();
        var services = new ServiceCollection();

        services.AddScoped(_ => new FixedTenant { Tenant = default });

        services.AddTorpor(NpgsqlProvider.Create(source), TorporMappings.AddTo, options =>
            options.TenantResolver = scope => scope.GetRequiredService<FixedTenant>()
        );

        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();
        var resolver = scope.ServiceProvider.GetRequiredService<FixedTenant>();

        await Assert
            .That(() => scope.ServiceProvider.GetRequiredService<IStatelessSession>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("valid tenant");

        var tenant = TenantIdentifier.From(Guid.NewGuid());
        resolver.Tenant = tenant;

        var session = scope.ServiceProvider.GetRequiredService<IStatelessSession>();

        await Assert.That(session.TenantIdentifier).IsEqualTo(tenant);
        await Assert
            .That(scope.ServiceProvider.GetRequiredService<ISession>().TenantIdentifier)
            .IsEqualTo(tenant);
        await Assert.That(resolver.Calls).IsEqualTo(2);
    }

    [Test]
    public async Task AStatelessFactoryReturningNullFailsClosed()
    {
        await using var source = Source();
        var services = new ServiceCollection();

        services.AddTorpor(NpgsqlProvider.Create(source), TorporMappings.AddTo, options =>
            options.TenantResolver = _ => null!
        );

        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();

        await Assert
            .That(() => scope.ServiceProvider.GetRequiredService<IStatelessSession>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("returned null");
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task StatelessRootResolutionIsRefusedWithoutCallingTheFactory(bool validateScopes)
    {
        await using var source = Source();
        var services = new ServiceCollection();
        var calls = 0;

        services.AddTorpor(NpgsqlProvider.Create(source), TorporMappings.AddTo, options =>
        {
            options.ValidateScopes = validateScopes;
            options.TenantResolver = _ =>
            {
                calls++;

                return new FixedTenant();
            };
        });

        await using var provider = services.BuildServiceProvider();

        await Assert
            .That(() => provider.GetRequiredService<IStatelessSession>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("root provider");
        await Assert.That(calls).IsEqualTo(0);
    }

    [Test]
    public async Task TenantlessCatalogIgnoresTheFactory()
    {
        await using var source = Source();
        var services = new ServiceCollection();

        services.AddTorpor(
            NpgsqlProvider.Create(source),
            _ => { },
            options =>
                options.TenantResolver = _ =>
                    throw new InvalidOperationException(
                        "a tenantless catalog must not resolve a tenant"
                    )
        );

        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();

        await Assert
            .That(scope.ServiceProvider.GetRequiredService<ISession>().TenantIdentifier)
            .IsNull();
    }

    [Test]
    public async Task DatabaseRoutingReceivesTheFactoryTenant()
    {
        await using var template = Source();
        await using var route = Source();
        var tenant = TenantIdentifier.From(Guid.NewGuid());
        var routes = new RecordingRoutes(NpgsqlProvider.Create(route));
        var services = new ServiceCollection();

        services.AddTorpor(
            NpgsqlProvider.Create(template),
            _ => { },
            options =>
            {
                options.TenantIsolation = TenantIsolation.Database(routes);
                options.TenantResolver = _ => new FixedTenant(tenant);
            }
        );

        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();

        var session = scope.ServiceProvider.GetRequiredService<ISession>();

        await Assert.That(session.TenantIdentifier).IsEqualTo(tenant);
        await Assert.That(routes.Resolved).IsEquivalentTo(new[] { tenant });
    }

    [Test]
    public async Task ExplicitGlobalSessionNeverCallsTheFactory()
    {
        await using var source = Source();
        var services = new ServiceCollection();

        services.AddTorpor(NpgsqlProvider.Create(source), TorporMappings.AddTo, options =>
            options.TenantResolver = _ =>
                throw new InvalidOperationException("global opening must not call the factory")
        );

        await using var provider = services.BuildServiceProvider(validateScopes: true);

        await using var global = provider
            .GetRequiredService<SessionFactory>()
            .OpenSession(TenantScope.Global);

        await Assert.That(global.TenantIdentifier).IsNull();
    }

    [Test]
    public async Task OverrideThatClearsTheFactoryFailsClosedWithoutAnyResolver()
    {
        await using var source = Source();
        var services = new ServiceCollection();

        services.AddTorpor(NpgsqlProvider.Create(source), TorporMappings.AddTo, options =>
            options.TenantResolver = _ => new FixedTenant()
        );
        services.PostConfigure<TorporOptions>(options => options.TenantResolver = null);

        await using var provider = services.BuildServiceProvider();

        await Assert
            .That(() => provider.GetRequiredService<SessionFactory>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("TorporOptions.TenantResolver");
    }

    [Test]
    public async Task ConfigureBeforeAddTorporSurvivesWhenAddTorporSetsNoFactory()
    {
        await using var source = Source();
        var services = new ServiceCollection();
        var chosen = new FixedTenant();

        services.Configure<TorporOptions>(options => options.TenantResolver = _ => chosen);
        services.AddTorpor(NpgsqlProvider.Create(source), TorporMappings.AddTo);

        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();

        await Assert
            .That(scope.ServiceProvider.GetRequiredService<ISession>().TenantIdentifier)
            .IsEqualTo(chosen.Tenant);
    }

    private static (TenantIdentifier? Session, TenantIdentifier? Stateless) BothTenants(
        IServiceProvider scope,
        bool statelessFirst
    )
    {
        if (statelessFirst)
        {
            var stateless = scope.GetRequiredService<IStatelessSession>().TenantIdentifier;

            return (scope.GetRequiredService<ISession>().TenantIdentifier, stateless);
        }

        var session = scope.GetRequiredService<ISession>().TenantIdentifier;

        return (session, scope.GetRequiredService<IStatelessSession>().TenantIdentifier);
    }

    private static NpgsqlDataSource Source() =>
        new NpgsqlSlimDataSourceBuilder("Host=localhost").Build();

    private sealed class FixedTenant(TenantIdentifier? tenant = null) : ITenantResolver
    {
        public TenantIdentifier Tenant { get; set; } =
            tenant ?? TenantIdentifier.From(Guid.NewGuid());
        public int Calls { get; private set; }

        public TenantIdentifier ResolveTenant()
        {
            Calls++;

            return Tenant;
        }
    }

    private sealed class MissingTenant : ITenantResolver
    {
        public TenantIdentifier ResolveTenant() => default;
    }

    private sealed class RecordingRoutes(DatabaseProvider route) : IMultiTenancyConnectionProvider
    {
        public List<TenantIdentifier> Resolved { get; } = [];

        public DatabaseProvider ResolveProvider(TenantIdentifier tenant)
        {
            Resolved.Add(tenant);

            return route;
        }
    }
}
