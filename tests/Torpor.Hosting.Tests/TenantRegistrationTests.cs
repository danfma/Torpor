using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Torpor.Hosting;
using Torpor.Mapping;
using Torpor.Npgsql;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;

namespace Torpor.Hosting.Tests;

public sealed class TenantRegistrationTests
{
    [Test]
    public async Task HostedColumnIsolationRequiresTenantWithOnlyGlobalMappings()
    {
        await using var source = Source();
        var services = new ServiceCollection();

        services.AddScoped<ITenantResolver>(_ => new ScopeTenant());
        services.AddTorpor(
            NpgsqlProvider.Create(source),
            _ => { },
            options => options.TenantIsolation = TenantIsolation.Column
        );

        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var factory = provider.GetRequiredService<SessionFactory>();

        await Assert.That(factory.RequiresTenant).IsTrue();
        await Assert.That(() => factory.OpenSession()).ThrowsExactly<InvalidOperationException>();
        await Assert
            .That(scope.ServiceProvider.GetRequiredService<ISession>().TenantIdentifier)
            .IsNotNull();
    }

    [Test]
    public async Task RegisteredTenantFactoryCanOpenExplicitGlobalSessionWithoutResolvingTenant()
    {
        await using var source = Source();
        var services = new ServiceCollection();

        services.AddScoped<ITenantResolver>(_ =>
            throw new InvalidOperationException("global opening must not resolve a tenant")
        );

        Register(services, source);

        await using var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<SessionFactory>();

        await using var global = factory.OpenSession(TenantScope.Global);

        await Assert.That(factory.RequiresTenant).IsTrue();
        await Assert.That(global.TenantIdentifier).IsNull();
        await Assert
            .That(() => global.Query<ScopedOrder>())
            .ThrowsExactly<InvalidOperationException>();
    }

    [Test]
    public async Task ScopedResolverBeforeAddTorporAndSingletonAfterFailsClosed()
    {
        await using var source = Source();
        var services = new ServiceCollection();
        var validated = new ScopeTenant();
        var shadow = new ScopeTenant();

        services.AddScoped<ITenantResolver>(_ => validated);
        Register(services, source);
        services.AddSingleton<ITenantResolver>(shadow);

        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        await Assert
            .That(() => scope.ServiceProvider.GetRequiredService<ISession>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("before AddTorpor");
        await Assert.That(validated.Calls).IsEqualTo(0);
        await Assert.That(shadow.Calls).IsEqualTo(0);
    }

    [Test]
    public async Task ScopedResolverTypeBeforeAddTorporAndSingletonAfterFailsClosed()
    {
        await using var source = Source();
        var services = new ServiceCollection();
        var shadow = new ScopeTenant();

        services.AddScoped<ITenantResolver, ScopeTenant>();
        Register(services, source);
        services.AddSingleton<ITenantResolver>(shadow);

        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        await Assert
            .That(() => scope.ServiceProvider.GetRequiredService<ISession>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("before AddTorpor");
        await Assert.That(shadow.Calls).IsEqualTo(0);
    }

    [Test]
    public async Task ScopedResolverBeforeAddTorporAndScopedAfterFailsClosed()
    {
        await using var source = Source();
        var services = new ServiceCollection();
        var validated = new ScopeTenant();
        var later = new ScopeTenant();

        services.AddScoped<ITenantResolver>(_ => validated);
        Register(services, source);
        services.AddScoped<ITenantResolver>(_ => later);

        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        await Assert
            .That(() => scope.ServiceProvider.GetRequiredService<ISession>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("before AddTorpor");
        await Assert.That(validated.Calls).IsEqualTo(0);
        await Assert.That(later.Calls).IsEqualTo(0);
    }

    [Test]
    public async Task ResolverReplacedAfterAddTorporFailsClosed()
    {
        // Replace keeps the number of registrations, so only the owned key can tell that the
        // public slot no longer yields the resolver Torpor validated: the reason AddTorpor adopts
        // the registration whenever the catalog may require a tenant (ADR-0013, Decision 9).
        await using var source = Source();
        var services = new ServiceCollection();
        var shadow = new ScopeTenant();

        services.AddScoped<ITenantResolver, ScopeTenant>();
        Register(services, source);
        services.Replace(ServiceDescriptor.Singleton<ITenantResolver>(shadow));

        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        await Assert
            .That(() => scope.ServiceProvider.GetRequiredService<ISession>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("before AddTorpor");
        await Assert.That(shadow.Calls).IsEqualTo(0);
    }

    [Test]
    public async Task TorporAndThePublicSlotShareOneScopedResolverInstance()
    {
        await using var source = Source();
        var services = new ServiceCollection();
        var validated = new ScopeTenant();

        services.AddScoped<ITenantResolver>(_ => validated);
        Register(services, source);

        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var session = scope.ServiceProvider.GetRequiredService<ISession>();

        await Assert
            .That(scope.ServiceProvider.GetRequiredService<ITenantResolver>())
            .IsSameReferenceAs(validated);
        await Assert.That(session.TenantIdentifier).IsEqualTo(validated.Tenant);
        await Assert.That(validated.Calls).IsEqualTo(1);
    }

    [Test]
    public async Task ResolverValidationUsesDescriptorsCapturedAtAddTorpor()
    {
        await using var source = Source();
        var services = new ServiceCollection();

        services.AddScoped<ITenantResolver>(_ => new ScopeTenant());
        services.AddTorpor(NpgsqlProvider.Create(source), TorporMappings.AddTo);

        await using var provider = services.BuildServiceProvider();

        services.Clear();

        await Assert.That(provider.GetRequiredService<SessionFactory>().RequiresTenant).IsTrue();
    }

    [Test]
    public async Task ResolverAddedAfterAddTorporCannotRewriteCapturedContract()
    {
        await using var source = Source();
        var services = Services(source);

        services.AddScoped<ITenantResolver>(_ => new ScopeTenant());

        await using var provider = services.BuildServiceProvider();

        await Assert
            .That(() => provider.GetRequiredService<SessionFactory>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("scoped ITenantResolver");
    }

    [Test]
    [Arguments(ServiceLifetime.Singleton)]
    [Arguments(ServiceLifetime.Transient)]
    public async Task NonScopedResolverRegistrationFailsBeforeResolution(ServiceLifetime lifetime)
    {
        await using var source = Source();
        var services = new ServiceCollection();
        var calls = new System.Collections.Generic.List<int>();

        ((IServiceCollection)services).Add(
            new ServiceDescriptor(
                typeof(ITenantResolver),
                _ =>
                {
                    calls.Add(1);

                    return new ScopeTenant();
                },
                lifetime
            )
        );

        Register(services, source);

        await using var provider = services.BuildServiceProvider();

        await Assert
            .That(() => provider.GetRequiredService<SessionFactory>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("scoped ITenantResolver");
        await Assert.That(calls).IsEmpty();
    }

    [Test]
    public async Task TenantResolverRunsOncePerScope()
    {
        await using var source = Source();
        var services = new ServiceCollection();

        services.AddScoped<ITenantResolver>(_ => new ScopeTenant());
        Register(services, source);

        await using var provider = services.BuildServiceProvider();
        await using var firstScope = provider.CreateAsyncScope();
        await using var secondScope = provider.CreateAsyncScope();
        var first = firstScope.ServiceProvider.GetRequiredService<ISession>();
        var repeated = firstScope.ServiceProvider.GetRequiredService<ISession>();
        var second = secondScope.ServiceProvider.GetRequiredService<ISession>();
        var resolver = (ScopeTenant)
            firstScope.ServiceProvider.GetRequiredService<ITenantResolver>();

        await Assert.That(first).IsSameReferenceAs(repeated);
        await Assert.That(first.TenantIdentifier).IsEqualTo(resolver.Tenant);
        await Assert.That(second.TenantIdentifier).IsNotEqualTo(first.TenantIdentifier);
        await Assert.That(resolver.Calls).IsEqualTo(1);
        await Assert.That(first.FlushMode).IsEqualTo(FlushMode.Commit);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task TenantRootResolutionIsAlwaysRefused(bool validateScopes)
    {
        await using var source = Source();
        var services = new ServiceCollection();
        var calls = new System.Collections.Generic.List<int>();

        services.AddScoped<ITenantResolver>(_ =>
        {
            calls.Add(1);

            return new ScopeTenant();
        });

        Register(services, source, validateScopes);

        await using var provider = services.BuildServiceProvider();

        await Assert
            .That(() => provider.GetRequiredService<ISession>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("root provider");
        await Assert.That(calls).IsEmpty();
    }

    [Test]
    public async Task MissingResolverFailsClosedWithClearError()
    {
        await using var source = Source();
        await using var provider = Services(source).BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        await Assert
            .That(() => scope.ServiceProvider.GetRequiredService<ISession>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("ITenantResolver");
    }

    [Test]
    public async Task InvalidResolvedTenantFailsClosedWithClearError()
    {
        await using var source = Source();
        var services = new ServiceCollection();

        services.AddScoped<ITenantResolver>(_ => new MissingTenant());
        Register(services, source);

        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        await Assert
            .That(() => scope.ServiceProvider.GetRequiredService<ISession>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("valid tenant");
    }

    [Test]
    public async Task RegisteredResolverReturningNullFailsClosedWithClearError()
    {
        await using var source = Source();
        var services = new ServiceCollection();

        services.AddScoped<ITenantResolver>(_ => null!);
        Register(services, source);

        await using var provider = services.BuildServiceProvider(validateScopes: true);

        await Assert.That(provider.GetRequiredService<SessionFactory>().RequiresTenant).IsTrue();

        await using var scope = provider.CreateAsyncScope();

        await Assert
            .That(() => scope.ServiceProvider.GetRequiredService<ISession>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("Tenant-enabled AddTorpor requires a scoped ITenantResolver");
    }

    [Test]
    public async Task ScopeRecoversWhenTenantIsSetAfterAFailedResolution()
    {
        await using var source = Source();
        var services = new ServiceCollection();

        services.AddScoped<ITenantResolver>(_ => new ScopeTenant { Tenant = default });
        Register(services, source);

        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();
        var resolver = (ScopeTenant)scope.ServiceProvider.GetRequiredService<ITenantResolver>();

        await Assert
            .That(() => scope.ServiceProvider.GetRequiredService<ISession>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("valid tenant");

        await Assert.That(resolver.Calls).IsEqualTo(1);

        var tenant = TenantIdentifier.From(Guid.NewGuid());
        resolver.Tenant = tenant;

        var session = scope.ServiceProvider.GetRequiredService<ISession>();
        var repeated = scope.ServiceProvider.GetRequiredService<ISession>();

        await Assert.That(session.TenantIdentifier).IsEqualTo(tenant);
        await Assert.That(repeated).IsSameReferenceAs(session);
        await Assert.That(resolver.Calls).IsEqualTo(2);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ASessionAndAStatelessSessionOfOneScopeShareOneTenantAndOneResolution(
        bool statelessFirst
    )
    {
        await using var source = Source();
        var services = new ServiceCollection();

        services.AddScoped<ITenantResolver>(_ => new ScopeTenant());
        Register(services, source);

        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var firstScope = provider.CreateAsyncScope();
        await using var secondScope = provider.CreateAsyncScope();
        var (session, stateless) = ScopedSessions.OpenBoth(
            firstScope.ServiceProvider,
            statelessFirst
        );
        var (other, otherStateless) = ScopedSessions.OpenBoth(
            secondScope.ServiceProvider,
            statelessFirst
        );
        var resolver = (ScopeTenant)
            firstScope.ServiceProvider.GetRequiredService<ITenantResolver>();
        var otherResolver = (ScopeTenant)
            secondScope.ServiceProvider.GetRequiredService<ITenantResolver>();

        await Assert.That(session.TenantIdentifier).IsEqualTo(resolver.Tenant);
        await Assert.That(stateless.TenantIdentifier).IsEqualTo(resolver.Tenant);
        await Assert.That(resolver.Calls).IsEqualTo(1);
        await Assert.That(stateless).IsNotSameReferenceAs(session);
        await Assert.That(other.TenantIdentifier).IsEqualTo(otherResolver.Tenant);
        await Assert.That(otherStateless.TenantIdentifier).IsEqualTo(otherResolver.Tenant);
        await Assert.That(otherResolver.Calls).IsEqualTo(1);
        await Assert.That(otherResolver.Tenant).IsNotEqualTo(resolver.Tenant);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task TheSecondSessionOfAScopeNeverSeesAnotherTenantThanTheFirst(
        bool statelessFirst
    )
    {
        await using var source = Source();
        var services = new ServiceCollection();

        services.AddScoped<ITenantResolver>(_ => new ScopeTenant());
        Register(services, source);

        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();
        var resolver = (ScopeTenant)scope.ServiceProvider.GetRequiredService<ITenantResolver>();
        var first = resolver.Tenant;

        var firstTenant = statelessFirst
            ? scope.ServiceProvider.GetRequiredService<IStatelessSession>().TenantIdentifier
            : scope.ServiceProvider.GetRequiredService<ISession>().TenantIdentifier;

        // The tenant context changes inside the scope: the resolved tenant is the scope's for good.
        resolver.Tenant = TenantIdentifier.From(Guid.NewGuid());

        var secondTenant = statelessFirst
            ? scope.ServiceProvider.GetRequiredService<ISession>().TenantIdentifier
            : scope.ServiceProvider.GetRequiredService<IStatelessSession>().TenantIdentifier;

        await Assert.That(firstTenant).IsEqualTo(first);
        await Assert.That(secondTenant).IsEqualTo(first);
        await Assert.That(resolver.Calls).IsEqualTo(1);
    }

    [Test]
    public async Task TheStatelessSessionAndThePublicSlotShareOneScopedResolverInstance()
    {
        await using var source = Source();
        var services = new ServiceCollection();
        var validated = new ScopeTenant();

        services.AddScoped<ITenantResolver>(_ => validated);
        Register(services, source);

        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var session = scope.ServiceProvider.GetRequiredService<IStatelessSession>();

        await Assert
            .That(scope.ServiceProvider.GetRequiredService<ITenantResolver>())
            .IsSameReferenceAs(validated);
        await Assert.That(session.TenantIdentifier).IsEqualTo(validated.Tenant);
        await Assert.That(validated.Calls).IsEqualTo(1);
    }

    [Test]
    public async Task StatelessResolverReplacedAfterAddTorporFailsClosed()
    {
        await using var source = Source();
        var services = new ServiceCollection();
        var shadow = new ScopeTenant();

        services.AddScoped<ITenantResolver, ScopeTenant>();
        Register(services, source);
        services.Replace(ServiceDescriptor.Singleton<ITenantResolver>(shadow));

        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        await Assert
            .That(() => scope.ServiceProvider.GetRequiredService<IStatelessSession>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("before AddTorpor");
        await Assert.That(shadow.Calls).IsEqualTo(0);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task StatelessTenantRootResolutionIsAlwaysRefused(bool validateScopes)
    {
        await using var source = Source();
        var services = new ServiceCollection();
        var calls = new System.Collections.Generic.List<int>();

        services.AddScoped<ITenantResolver>(_ =>
        {
            calls.Add(1);

            return new ScopeTenant();
        });

        Register(services, source, validateScopes);

        await using var provider = services.BuildServiceProvider();

        await Assert
            .That(() => provider.GetRequiredService<IStatelessSession>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("root provider");
        await Assert.That(calls).IsEmpty();
    }

    [Test]
    public async Task StatelessMissingResolverFailsClosedWithClearError()
    {
        await using var source = Source();
        await using var provider = Services(source).BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        await Assert
            .That(() => scope.ServiceProvider.GetRequiredService<IStatelessSession>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("ITenantResolver");
    }

    [Test]
    public async Task StatelessInvalidResolvedTenantFailsClosedWithClearError()
    {
        await using var source = Source();
        var services = new ServiceCollection();

        services.AddScoped<ITenantResolver>(_ => new MissingTenant());
        Register(services, source);

        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        await Assert
            .That(() => scope.ServiceProvider.GetRequiredService<IStatelessSession>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("valid tenant");
    }

    [Test]
    public async Task StatelessRegisteredResolverReturningNullFailsClosedWithClearError()
    {
        await using var source = Source();
        var services = new ServiceCollection();

        services.AddScoped<ITenantResolver>(_ => null!);
        Register(services, source);

        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();

        await Assert
            .That(() => scope.ServiceProvider.GetRequiredService<IStatelessSession>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("Tenant-enabled AddTorpor requires a scoped ITenantResolver");
    }

    [Test]
    public async Task StatelessScopeRecoversWhenTenantIsSetAfterAFailedResolution()
    {
        await using var source = Source();
        var services = new ServiceCollection();

        services.AddScoped<ITenantResolver>(_ => new ScopeTenant { Tenant = default });
        Register(services, source);

        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();
        var resolver = (ScopeTenant)scope.ServiceProvider.GetRequiredService<ITenantResolver>();

        await Assert
            .That(() => scope.ServiceProvider.GetRequiredService<IStatelessSession>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("valid tenant");

        await Assert.That(resolver.Calls).IsEqualTo(1);

        var tenant = TenantIdentifier.From(Guid.NewGuid());
        resolver.Tenant = tenant;

        var session = scope.ServiceProvider.GetRequiredService<IStatelessSession>();
        var repeated = scope.ServiceProvider.GetRequiredService<IStatelessSession>();

        await Assert.That(session.TenantIdentifier).IsEqualTo(tenant);
        await Assert.That(repeated).IsSameReferenceAs(session);
        await Assert.That(resolver.Calls).IsEqualTo(2);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AFailureThroughOneSessionTypeNeitherPoisonsNorHidesTheRecoveryOfTheOther(
        bool statelessFails
    )
    {
        await using var source = Source();
        var services = new ServiceCollection();

        services.AddScoped<ITenantResolver>(_ => new ScopeTenant { Tenant = default });
        Register(services, source);

        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();
        var resolver = (ScopeTenant)scope.ServiceProvider.GetRequiredService<ITenantResolver>();

        await Assert
            .That(() => ScopedSessions.OpenOne(scope.ServiceProvider, statelessFails))
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("valid tenant");

        var tenant = TenantIdentifier.From(Guid.NewGuid());
        resolver.Tenant = tenant;

        var recovered = ScopedSessions.OpenOne(scope.ServiceProvider, !statelessFails);
        var other = ScopedSessions.OpenOne(scope.ServiceProvider, statelessFails);

        await Assert.That(recovered).IsEqualTo(tenant);
        await Assert.That(other).IsEqualTo(tenant);
        await Assert.That(resolver.Calls).IsEqualTo(2);
    }

    [Test]
    public async Task BothSessionsAreDisposedByTheirScope()
    {
        await using var source = Source();
        var services = new ServiceCollection();

        services.AddScoped<ITenantResolver>(_ => new ScopeTenant());
        Register(services, source);

        await using var provider = services.BuildServiceProvider(validateScopes: true);
        var scope = provider.CreateAsyncScope();
        var (session, stateless) = ScopedSessions.OpenBoth(
            scope.ServiceProvider,
            statelessFirst: false
        );

        await scope.DisposeAsync();

        await Assert.That(session.State).IsEqualTo(SessionState.Closed);
        await Assert.That(stateless.State).IsEqualTo(SessionState.Closed);
    }

    [Test]
    public async Task BothSessionTypesResolvedAtOnceFromSeveralThreadsShareOneResolution()
    {
        await using var source = Source();
        var services = new ServiceCollection();
        var resolver = new SlowTenant();

        services.AddScoped<ITenantResolver>(_ => resolver);
        Register(services, source);

        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();
        const int callers = 16;
        using var start = new Barrier(callers);

        // Dedicated threads: a barrier over thread-pool work would wait for the pool to grow.
        var resolutions = Enumerable
            .Range(0, callers)
            .Select(caller =>
                Task.Factory.StartNew(
                    () =>
                    {
                        start.SignalAndWait();

                        return ScopedSessions.OpenOne(scope.ServiceProvider, caller % 2 == 0);
                    },
                    CancellationToken.None,
                    TaskCreationOptions.LongRunning,
                    TaskScheduler.Default
                )
            )
            .ToArray();

        var tenants = await Task.WhenAll(resolutions);

        await Assert.That(tenants.Distinct().Count()).IsEqualTo(1);
        await Assert.That(tenants[0]).IsEqualTo(resolver.Tenant);
        await Assert.That(resolver.Calls).IsEqualTo(1);
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task AResolverThatResolvesASessionFailsClearlyInsteadOfRecursing(
        bool statelessAsked,
        bool statelessInsideResolver
    )
    {
        await using var source = Source();
        var services = new ServiceCollection();

        services.AddScoped<ITenantResolver>(scope =>
        {
            _ = ScopedSessions.OpenOne(scope, statelessInsideResolver);

            return new ScopeTenant();
        });

        Register(services, source);

        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();

        await Assert
            .That(() => ScopedSessions.OpenOne(scope.ServiceProvider, statelessAsked))
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("must not resolve a session");

        // The refusal is not remembered as a tenant, and not as a stuck resolution either.
        await Assert
            .That(() => ScopedSessions.OpenOne(scope.ServiceProvider, !statelessAsked))
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("must not resolve a session");
    }

    [Test]
    public async Task AnExplicitGlobalStatelessSessionNeverResolvesTheTenant()
    {
        await using var source = Source();
        var services = new ServiceCollection();
        var resolver = new ScopeTenant();

        services.AddScoped<ITenantResolver>(_ => resolver);
        Register(services, source);

        await using var provider = services.BuildServiceProvider(validateScopes: true);
        var factory = provider.GetRequiredService<SessionFactory>();

        await using var global = factory.OpenStatelessSession(TenantScope.Global);

        await Assert.That(global.TenantIdentifier).IsNull();
        await Assert.That(resolver.Calls).IsEqualTo(0);

        await using var scope = provider.CreateAsyncScope();
        var scoped = scope.ServiceProvider.GetRequiredService<IStatelessSession>();

        await Assert.That(scoped.TenantIdentifier).IsEqualTo(resolver.Tenant);
        await Assert.That(global.TenantIdentifier).IsNull();
        await Assert.That(resolver.Calls).IsEqualTo(1);
    }

    [Test]
    public async Task NonTenantHostingNeverResolvesTheTenantPortForTheStatelessSession()
    {
        await using var source = Source();
        var services = new ServiceCollection();

        services.AddScoped<ITenantResolver>(_ =>
            throw new InvalidOperationException("unneeded resolver")
        );
        services.AddTorpor(NpgsqlProvider.Create(source), _ => { });

        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        await Assert
            .That(scope.ServiceProvider.GetRequiredService<IStatelessSession>().TenantIdentifier)
            .IsNull();
    }

    [Test]
    public async Task StartupDoesNotResolveAScopedTenant()
    {
        await using var source = Source();
        var services = new ServiceCollection();

        services.AddScoped<ITenantResolver>(_ =>
            throw new InvalidOperationException("scoped resolver was captured")
        );

        Register(services, source);

        await using var provider = services.BuildServiceProvider();

        foreach (var service in provider.GetServices<IHostedService>())
        {
            await ((IHostedLifecycleService)service).StartingAsync(CancellationToken.None);
        }

        await Assert.That(provider.GetRequiredService<SessionFactory>().RequiresTenant).IsTrue();
    }

    [Test]
    public async Task NonTenantHostingNeverResolvesTheTenantPort()
    {
        await using var source = Source();
        var services = new ServiceCollection();

        services.AddScoped<ITenantResolver>(_ =>
            throw new InvalidOperationException("unneeded resolver")
        );
        services.AddTorpor(NpgsqlProvider.Create(source), _ => { });

        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        await Assert
            .That(scope.ServiceProvider.GetRequiredService<ISession>().TenantIdentifier)
            .IsNull();
    }

    private static NpgsqlDataSource Source() =>
        new NpgsqlSlimDataSourceBuilder("Host=localhost").Build();

    private static ServiceCollection Services(NpgsqlDataSource source, bool validateScopes = true)
    {
        var services = new ServiceCollection();

        Register(services, source, validateScopes);

        return services;
    }

    private static void Register(
        ServiceCollection services,
        NpgsqlDataSource source,
        bool validateScopes = true
    )
    {
        services.AddTorpor(NpgsqlProvider.Create(source), TorporMappings.AddTo, options =>
        {
            options.ValidateScopes = validateScopes;
            options.DefaultFlushMode = FlushMode.Commit;
        });
    }

    private sealed class ScopeTenant : ITenantResolver
    {
        public TenantIdentifier Tenant { get; set; } = TenantIdentifier.From(Guid.NewGuid());
        public int Calls { get; private set; }

        public TenantIdentifier ResolveTenant()
        {
            Calls++;

            return Tenant;
        }
    }

    private sealed class SlowTenant : ITenantResolver
    {
        private int _calls;

        public TenantIdentifier Tenant { get; } = TenantIdentifier.From(Guid.NewGuid());
        public int Calls => Volatile.Read(ref _calls);

        public TenantIdentifier ResolveTenant()
        {
            Interlocked.Increment(ref _calls);
            Thread.Sleep(50);

            return Tenant;
        }
    }

    private sealed class MissingTenant : ITenantResolver
    {
        public TenantIdentifier ResolveTenant() => default;
    }
}

internal sealed class ScopedOrder
{
    public int Id { get; private set; }
    public Guid Tenant { get; private set; }
}

internal sealed class ScopedOrderMapping : ClassMapping<ScopedOrder>
{
    public ScopedOrderMapping()
    {
        Table("scoped_orders");
        Id<int>("<Id>k__BackingField");
        TenantId(order => order.Tenant);
    }
}
