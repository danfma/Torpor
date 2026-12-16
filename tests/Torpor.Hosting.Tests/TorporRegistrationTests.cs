using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Torpor.Hosting;
using Torpor.Npgsql;
using Torpor.Sessions;
using Torpor.Sql.Providers;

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
            .That(() => services.AddTorpor((DatabaseProvider)null!, _ => { }))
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

        var exception = await Assert
            .That(() =>
                services.AddTorpor(
                    NpgsqlProvider.Create(dataSource),
                    _ => { },
                    options => options.DefaultFlushMode = (FlushMode)(-1)
                )
            )
            .Throws<ArgumentOutOfRangeException>();

        await Assert.That(exception!.ParamName).IsEqualTo(nameof(TorporOptions.DefaultFlushMode));

        await Assert.That(services).IsEmpty();
    }

    [Test]
    public async Task InvalidCatalogFailsHostedServiceStart()
    {
        await using var dataSource = DataSource();
        var services = new ServiceCollection();

        services.AddTorpor(NpgsqlProvider.Create(dataSource), _ =>
            throw new InvalidOperationException("invalid catalog")
        );

        await using var provider = services.BuildServiceProvider();
        var hostedService = (IHostedLifecycleService)
            provider.GetServices<IHostedService>().Single();

        await Assert
            .That(async () => await hostedService.StartingAsync(CancellationToken.None))
            .Throws<InvalidOperationException>()
            .WithMessage("invalid catalog");
    }

    [Test]
    public async Task MappingValidationRunsBeforeAnEarlierHostedServiceStarts()
    {
        await using var dataSource = DataSource();
        var builder = Host.CreateApplicationBuilder();
        var start = new HostedServiceStart();

        builder.Services.AddSingleton(start);
        builder.Services.AddHostedService<SessionOpeningHostedService>();
        builder.Services.AddTorpor(NpgsqlProvider.Create(dataSource), _ =>
            throw new InvalidOperationException("invalid catalog")
        );

        using var host = builder.Build();

        await Assert
            .That(async () => await host.StartAsync())
            .Throws<InvalidOperationException>()
            .WithMessage("invalid catalog");
        await Assert.That(start.Called).IsFalse();
    }

    [Test]
    public async Task StartupValidationCanBeDisabled()
    {
        await using var dataSource = DataSource();
        var services = new ServiceCollection();

        services.AddTorpor(
            NpgsqlProvider.Create(dataSource),
            _ => throw new InvalidOperationException("invalid catalog"),
            options => options.ValidateMappingsOnStart = false
        );

        await using var provider = services.BuildServiceProvider();

        await Assert.That(provider.GetServices<IHostedService>()).IsEmpty();
    }

    [Test]
    public async Task AddTorporCanOnlyBeCalledOnce()
    {
        await using var dataSource = DataSource();
        var services = new ServiceCollection();

        services.AddTorpor(NpgsqlProvider.Create(dataSource), _ => { });

        await Assert
            .That(() => services.AddTorpor(NpgsqlProvider.Create(dataSource), _ => { }))
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task ResolvesTheDatabaseProviderFromTheContainer()
    {
        await using var dataSource = DataSource();
        var services = new ServiceCollection();

        services.AddSingleton(dataSource);
        services.AddTorpor(
            serviceProvider =>
                NpgsqlProvider.Create(serviceProvider.GetRequiredService<NpgsqlDataSource>()),
            _ => { }
        );

        await using var provider = services.BuildServiceProvider();

        await Assert
            .That(provider.GetRequiredService<SessionFactory>().Provider.DataSource)
            .IsSameReferenceAs(dataSource);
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
    public async Task RegistersOneStatelessSessionPerScopeBesideTheSession()
    {
        await using var dataSource = DataSource();
        await using var provider = Services(dataSource).BuildServiceProvider();
        await using var firstScope = provider.CreateAsyncScope();
        await using var secondScope = provider.CreateAsyncScope();

        var first = firstScope.ServiceProvider.GetRequiredService<IStatelessSession>();
        var repeated = firstScope.ServiceProvider.GetRequiredService<IStatelessSession>();
        var second = secondScope.ServiceProvider.GetRequiredService<IStatelessSession>();
        var session = firstScope.ServiceProvider.GetRequiredService<ISession>();

        await Assert.That(first).IsSameReferenceAs(repeated);
        await Assert.That(first).IsNotSameReferenceAs(second);
        await Assert.That(first).IsNotSameReferenceAs(session);
        await Assert.That(first.TenantIdentifier).IsNull();
    }

    [Test]
    public async Task RegistersTheStatelessSessionWithScopedLifetime()
    {
        await using var dataSource = DataSource();
        var services = Services(dataSource);
        var registration = services.Single(descriptor =>
            descriptor.ServiceType == typeof(IStatelessSession)
        );

        await Assert.That(registration.Lifetime).IsEqualTo(ServiceLifetime.Scoped);
    }

    [Test]
    public async Task DisposesTheStatelessSessionWithItsScope()
    {
        await using var dataSource = DataSource();
        await using var provider = Services(dataSource).BuildServiceProvider();
        var scope = provider.CreateAsyncScope();
        var session = scope.ServiceProvider.GetRequiredService<IStatelessSession>();

        await Assert.That(session.State).IsEqualTo(SessionState.Open);

        await scope.DisposeAsync();

        await Assert.That(session.State).IsEqualTo(SessionState.Closed);
    }

    [Test]
    public async Task DisposesTheStatelessSessionWithItsSynchronousScope()
    {
        await using var dataSource = DataSource();
        using var provider = Services(dataSource).BuildServiceProvider();
        var scope = provider.CreateScope();
        var session = scope.ServiceProvider.GetRequiredService<IStatelessSession>();

        scope.Dispose();

        await Assert.That(session.State).IsEqualTo(SessionState.Closed);
    }

    [Test]
    public async Task RejectsRootStatelessSessionResolutionWithoutContainerValidation()
    {
        await using var dataSource = DataSource();
        await using var provider = Services(dataSource).BuildServiceProvider();

        await Assert
            .That(() => provider.GetRequiredService<IStatelessSession>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining(
                "IStatelessSession must be resolved from a dependency-injection scope"
            );
    }

    [Test]
    public async Task AllowsContainerProvidedScopeValidationInsteadForTheStatelessSession()
    {
        await using var dataSource = DataSource();
        var services = new ServiceCollection();

        services.AddTorpor(
            NpgsqlProvider.Create(dataSource),
            _ => { },
            options => options.ValidateScopes = false
        );

        await using var provider = services.BuildServiceProvider();

        await Assert.That(provider.GetRequiredService<IStatelessSession>()).IsNotNull();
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
    public async Task HandsTheContainersLoggerFactoryAndTheObservabilityOptionsToTheFactory()
    {
        await using var dataSource = DataSource();
        var services = new ServiceCollection();

        services.AddLogging();
        services.AddTorpor(
            NpgsqlProvider.Create(dataSource),
            _ => { },
            options =>
            {
                options.LogParameterValues = true;
                options.TraceStatementText = true;
            }
        );

        await using var provider = services.BuildServiceProvider();

        var diagnostics = provider.GetRequiredService<SessionFactory>().Diagnostics;

        await Assert
            .That(diagnostics.LoggerFactory)
            .IsSameReferenceAs(provider.GetRequiredService<ILoggerFactory>());
        await Assert.That(diagnostics.LogParameterValues).IsTrue();
        await Assert.That(diagnostics.TraceStatementText).IsTrue();
    }

    [Test]
    public async Task AContainerWithoutLoggingGivesTheFactoryNoLoggerAndMasksByDefault()
    {
        await using var dataSource = DataSource();
        await using var provider = Services(dataSource).BuildServiceProvider();

        var diagnostics = provider.GetRequiredService<SessionFactory>().Diagnostics;

        await Assert.That(diagnostics.LoggerFactory).IsNull();
        await Assert.That(diagnostics.LogParameterValues).IsFalse();
        await Assert.That(diagnostics.TraceStatementText).IsFalse();
    }

    private static NpgsqlDataSource DataSource() =>
        new NpgsqlSlimDataSourceBuilder("Host=localhost").Build();

    private static ServiceCollection Services(NpgsqlDataSource dataSource)
    {
        var services = new ServiceCollection();

        services.AddTorpor(NpgsqlProvider.Create(dataSource), _ => { });

        return services;
    }

    private sealed class HostedServiceStart
    {
        public bool Called { get; set; }
    }

    private sealed class SessionOpeningHostedService(
        IServiceScopeFactory scopes,
        HostedServiceStart start
    ) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            start.Called = true;

            using var scope = scopes.CreateScope();
            _ = scope.ServiceProvider.GetRequiredService<ISession>();

            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
