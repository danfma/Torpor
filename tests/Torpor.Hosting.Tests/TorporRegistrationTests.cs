using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Torpor.Hosting;
using Torpor.Npgsql;
using Torpor.Sessions;

namespace Torpor.Hosting.Tests;

public sealed class TorporRegistrationTests
{
    [Test]
    public async Task RegistersOneSessionFactoryForTheContainer()
    {
        await using var dataSource = DataSource();
        await using var provider = Services(dataSource).BuildServiceProvider();

        var first = provider.GetRequiredService<SessionFactory>();
        var second = provider.GetRequiredService<SessionFactory>();

        await Assert.That(first).IsSameReferenceAs(second);
    }

    [Test]
    public async Task RegistersOneSessionPerScope()
    {
        await using var dataSource = DataSource();
        await using var provider = Services(dataSource).BuildServiceProvider();
        await using var firstScope = provider.CreateAsyncScope();
        await using var secondScope = provider.CreateAsyncScope();

        var first = firstScope.ServiceProvider.GetRequiredService<ISession>();
        var repeated = firstScope.ServiceProvider.GetRequiredService<ISession>();
        var second = secondScope.ServiceProvider.GetRequiredService<ISession>();

        await Assert.That(first).IsSameReferenceAs(repeated);
        await Assert.That(first).IsNotSameReferenceAs(second);
    }

    [Test]
    public async Task RegistersTheSessionWithScopedLifetime()
    {
        await using var dataSource = DataSource();
        var services = Services(dataSource);
        var registration = services.Single(descriptor =>
            descriptor.ServiceType == typeof(ISession)
        );

        await Assert.That(registration.Lifetime).IsEqualTo(ServiceLifetime.Scoped);
    }

    [Test]
    public async Task DisposesTheSessionWithItsScope()
    {
        await using var dataSource = DataSource();
        await using var provider = Services(dataSource).BuildServiceProvider();
        var scope = provider.CreateAsyncScope();
        var session = scope.ServiceProvider.GetRequiredService<ISession>();

        await scope.DisposeAsync();

        await Assert
            .That(() => session.FlushMode = FlushMode.Commit)
            .Throws<ObjectDisposedException>();
    }

    [Test]
    public async Task ValidatesRequiredRegistrationOptionsBeforeChangingTheServices()
    {
        await using var dataSource = DataSource();
        var services = new ServiceCollection();
        var provider = NpgsqlProvider.Create(dataSource);

        await Assert
            .That(() => TorporServiceCollectionExtensions.AddTorpor(null!, provider, _ => { }))
            .Throws<ArgumentNullException>();
        await Assert
            .That(() => services.AddTorpor(null!, _ => { }))
            .Throws<ArgumentNullException>();
        await Assert
            .That(() => services.AddTorpor(provider, null!))
            .Throws<ArgumentNullException>();
        await Assert.That(services).IsEmpty();
    }

    [Test]
    public async Task AppliesTheConfiguredDefaultFlushModeToEachSession()
    {
        await using var dataSource = DataSource();
        var services = new ServiceCollection();

        services.AddTorpor(
            NpgsqlProvider.Create(dataSource),
            _ => { },
            options => options.DefaultFlushMode = FlushMode.Commit
        );

        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var session = scope.ServiceProvider.GetRequiredService<ISession>();

        await Assert.That(session.FlushMode).IsEqualTo(FlushMode.Commit);
    }

    [Test]
    public async Task RejectsAnUnknownDefaultFlushModeBeforeChangingTheServices()
    {
        await using var dataSource = DataSource();
        var services = new ServiceCollection();

        await Assert
            .That(() =>
                services.AddTorpor(
                    NpgsqlProvider.Create(dataSource),
                    _ => { },
                    options => options.DefaultFlushMode = (FlushMode)(-1)
                )
            )
            .Throws<ArgumentOutOfRangeException>();

        await Assert.That(services).IsEmpty();
    }

    [Test]
    public async Task RejectsRootSessionResolutionWithoutContainerValidation()
    {
        await using var dataSource = DataSource();
        await using var provider = Services(dataSource).BuildServiceProvider();

        await Assert
            .That(() => provider.GetRequiredService<ISession>())
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task AllowsContainerProvidedScopeValidationInstead()
    {
        await using var dataSource = DataSource();
        var services = new ServiceCollection();

        services.AddTorpor(
            NpgsqlProvider.Create(dataSource),
            _ => { },
            options => options.ValidateScopes = false
        );

        await using var provider = services.BuildServiceProvider();

        await Assert.That(provider.GetRequiredService<ISession>()).IsNotNull();
    }

    [Test]
    public async Task DisposesTheSessionWithItsSynchronousScope()
    {
        await using var dataSource = DataSource();
        using var provider = Services(dataSource).BuildServiceProvider();
        var scope = provider.CreateScope();
        var session = scope.ServiceProvider.GetRequiredService<ISession>();

        scope.Dispose();

        await Assert
            .That(() => session.FlushMode = FlushMode.Commit)
            .Throws<ObjectDisposedException>();
    }

    [Test]
    public async Task FreezesOptionsBeforeTheFactoryIsResolved()
    {
        await using var dataSource = DataSource();
        var services = new ServiceCollection();
        var captured = new System.Collections.Generic.List<TorporOptions>();

        services.AddTorpor(
            NpgsqlProvider.Create(dataSource),
            _ => { },
            configured =>
            {
                configured.DefaultFlushMode = FlushMode.Commit;
                captured.Add(configured);
            }
        );

        captured.Single().DefaultFlushMode = FlushMode.Manual;

        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        await Assert
            .That(scope.ServiceProvider.GetRequiredService<ISession>().FlushMode)
            .IsEqualTo(FlushMode.Commit);
    }

    [Test]
    public async Task KeepsTheFutureTenantResolverDormant()
    {
        await using var dataSource = DataSource();
        var services = Services(dataSource);

        services.AddScoped<ITorporTenantResolver>(_ =>
            throw new InvalidOperationException("The reserved seam must remain dormant.")
        );

        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        _ = scope.ServiceProvider.GetRequiredService<ISession>();

        await Assert.That(scope.ServiceProvider.GetRequiredService<ISession>()).IsNotNull();
    }

    private static NpgsqlDataSource DataSource() =>
        new NpgsqlSlimDataSourceBuilder("Host=localhost").Build();

    private static ServiceCollection Services(NpgsqlDataSource dataSource)
    {
        var services = new ServiceCollection();

        services.AddTorpor(NpgsqlProvider.Create(dataSource), _ => { });

        return services;
    }
}
