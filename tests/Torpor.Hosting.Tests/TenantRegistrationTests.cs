using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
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
        public TenantIdentifier Tenant { get; } = TenantIdentifier.From(Guid.NewGuid());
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
