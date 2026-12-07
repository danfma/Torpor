using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Torpor.Hosting;
using Torpor.Npgsql;
using Torpor.Sessions;
using Torpor.Sessions.Queries;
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
    public async Task AsyncScopeDisposalUsesSessionDisposeAsync()
    {
        await using var dataSource = DataSource();
        var services = Services(dataSource);
        var disposal = new SessionDisposal();

        services.AddScoped<ISession>(serviceProvider => new RecordingSession(
            serviceProvider.GetRequiredService<SessionFactory>().OpenSession(),
            disposal
        ));

        await using var provider = services.BuildServiceProvider();
        var scope = provider.CreateAsyncScope();

        _ = scope.ServiceProvider.GetRequiredService<ISession>();

        await scope.DisposeAsync();

        await Assert.That(disposal.Synchronous).IsFalse();
        await Assert.That(disposal.Asynchronous).IsTrue();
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
        var hostedService = provider.GetServices<IHostedService>().Single();

        await Assert
            .That(async () => await hostedService.StartAsync(CancellationToken.None))
            .Throws<InvalidOperationException>()
            .WithMessage("invalid catalog");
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

    private static NpgsqlDataSource DataSource() =>
        new NpgsqlSlimDataSourceBuilder("Host=localhost").Build();

    private static ServiceCollection Services(NpgsqlDataSource dataSource)
    {
        var services = new ServiceCollection();

        services.AddTorpor(NpgsqlProvider.Create(dataSource), _ => { });

        return services;
    }

    private sealed class SessionDisposal
    {
        public bool Synchronous { get; set; }

        public bool Asynchronous { get; set; }
    }

    private sealed class RecordingSession(ISession session, SessionDisposal disposal) : ISession
    {
        public FlushMode FlushMode
        {
            get => session.FlushMode;
            set => session.FlushMode = value;
        }

        public TEntity? Get<TEntity, TId>(TId id)
            where TEntity : class
            where TId : notnull, IEquatable<TId> => session.Get<TEntity, TId>(id);

        public ValueTask<TEntity?> GetAsync<TEntity, TId>(
            TId id,
            CancellationToken cancellationToken = default
        )
            where TEntity : class
            where TId : notnull, IEquatable<TId> =>
            session.GetAsync<TEntity, TId>(id, cancellationToken);

        public void Initialize<TElement>(IEnumerable<TElement> collection)
            where TElement : class => session.Initialize(collection);

        public ValueTask InitializeAsync<TElement>(
            IEnumerable<TElement> collection,
            CancellationToken cancellationToken = default
        )
            where TElement : class => session.InitializeAsync(collection, cancellationToken);

        public void Add<TEntity>(TEntity entity)
            where TEntity : class => session.Add(entity);

        public void Delete<TEntity>(TEntity entity)
            where TEntity : class => session.Delete(entity);

        public void Flush() => session.Flush();

        public ValueTask FlushAsync(CancellationToken cancellationToken = default) =>
            session.FlushAsync(cancellationToken);

        public ISessionTransaction BeginTransaction() => session.BeginTransaction();

        public ValueTask<ISessionTransaction> BeginTransactionAsync(
            CancellationToken cancellationToken = default
        ) => session.BeginTransactionAsync(cancellationToken);

        public ISQLQuery CreateSQLQuery(
            [InterpolatedStringHandlerArgument("")] ref SqlQueryHandler sql
        ) => session.CreateSQLQuery(ref sql);

        public PreparedSqlQuery PrepareSQLQuery() => session.PrepareSQLQuery();

        public void Dispose()
        {
            disposal.Synchronous = true;
            session.Dispose();
        }

        public async ValueTask DisposeAsync()
        {
            disposal.Asynchronous = true;

            await session.DisposeAsync();
        }
    }
}
