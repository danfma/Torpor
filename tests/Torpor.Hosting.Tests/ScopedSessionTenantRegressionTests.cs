using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Torpor.Hosting;
using Torpor.Npgsql;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql.Providers;

namespace Torpor.Hosting.Tests;

/// <summary>
/// Regression tests pinning how scoped <see cref="ISession"/> resolves the scope's tenant
/// (ADR-0013, Decision 9) before ADR-0033 Decision 6 / Slice 5 moves tenant resolution into an
/// internal per-scope holder.
/// </summary>
public sealed class ScopedSessionTenantRegressionTests
{
    public enum ResolverSource
    {
        RegisteredFactory,
        RegisteredType,
        OptionsFactory,
    }

    public enum MissingResolverKind
    {
        Unregistered,
        RegisteredReturnsNull,
        OptionsFactoryReturnsNull,
    }

    public enum TenancyMode
    {
        MappedTenantId,
        ColumnIsolation,
        DatabaseRouting,
    }

    [Test]
    [Arguments(ResolverSource.RegisteredFactory)]
    [Arguments(ResolverSource.RegisteredType)]
    [Arguments(ResolverSource.OptionsFactory)]
    public async Task ResolvesTheResolverFromEachSessionScope(ResolverSource source)
    {
        await using var baseSource = BaseSource();
        var spySource = new SpyDataSource();
        var tracker = new ResolverTracker();
        var seenProviders = new List<IServiceProvider>();
        var services = new ServiceCollection();

        services.AddSingleton(tracker);
        services.AddScoped<ScopeContext>();

        switch (source)
        {
            case ResolverSource.RegisteredFactory:
                services.AddScoped<ITenantResolver>(sp =>
                {
                    seenProviders.Add(sp);

                    return new ContextTenantResolver(
                        sp.GetRequiredService<ScopeContext>(),
                        tracker
                    );
                });
                break;

            case ResolverSource.RegisteredType:
                services.AddScoped<ITenantResolver, ContextTenantResolver>();
                break;
        }

        services.AddTorpor(Provider(baseSource, spySource), TorporMappings.AddTo, options =>
        {
            if (source == ResolverSource.OptionsFactory)
            {
                options.TenantResolver = sp =>
                {
                    seenProviders.Add(sp);

                    return new ContextTenantResolver(
                        sp.GetRequiredService<ScopeContext>(),
                        tracker
                    );
                };
            }
        });

        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var firstScope = provider.CreateAsyncScope();
        await using var secondScope = provider.CreateAsyncScope();

        var tenantA = TenantIdentifier.From(Guid.NewGuid());
        var tenantB = TenantIdentifier.From(Guid.NewGuid());

        firstScope.ServiceProvider.GetRequiredService<ScopeContext>().Tenant = tenantA;
        secondScope.ServiceProvider.GetRequiredService<ScopeContext>().Tenant = tenantB;

        var firstSession = firstScope.ServiceProvider.GetRequiredService<ISession>();
        var secondSession = secondScope.ServiceProvider.GetRequiredService<ISession>();

        await Assert.That(firstSession).IsNotSameReferenceAs(secondSession);
        await Assert.That(firstSession.TenantIdentifier).IsEqualTo(tenantA);
        await Assert.That(secondSession.TenantIdentifier).IsEqualTo(tenantB);
        await Assert.That(tracker.Created.Count).IsEqualTo(2);
        await Assert.That(tracker.Created[0].Calls).IsEqualTo(1);
        await Assert.That(tracker.Created[1].Calls).IsEqualTo(1);

        if (source is ResolverSource.RegisteredFactory or ResolverSource.OptionsFactory)
        {
            await Assert.That(seenProviders.Count).IsEqualTo(2);
            await Assert.That(seenProviders[0]).IsSameReferenceAs(firstScope.ServiceProvider);
            await Assert.That(seenProviders[1]).IsSameReferenceAs(secondScope.ServiceProvider);
            await Assert.That(seenProviders[0]).IsNotSameReferenceAs(provider);
            await Assert.That(seenProviders[1]).IsNotSameReferenceAs(provider);
        }

        if (source is ResolverSource.RegisteredFactory or ResolverSource.RegisteredType)
        {
            var firstResolver = firstScope.ServiceProvider.GetRequiredService<ITenantResolver>();
            var secondResolver = secondScope.ServiceProvider.GetRequiredService<ITenantResolver>();

            await Assert.That(firstResolver).IsSameReferenceAs(tracker.Created[0]);
            await Assert.That(secondResolver).IsSameReferenceAs(tracker.Created[1]);
            await Assert.That(firstResolver).IsNotSameReferenceAs(secondResolver);
        }

        await Assert.That(spySource.Opens).IsEqualTo(0);
    }

    [Test]
    [Arguments(ResolverSource.RegisteredFactory, false)]
    [Arguments(ResolverSource.RegisteredFactory, true)]
    [Arguments(ResolverSource.RegisteredType, false)]
    [Arguments(ResolverSource.RegisteredType, true)]
    [Arguments(ResolverSource.OptionsFactory, false)]
    [Arguments(ResolverSource.OptionsFactory, true)]
    public async Task CallsResolveTenantOncePerScopeAcrossRepeatedSessionResolutions(
        ResolverSource source,
        bool databaseRouting
    )
    {
        await using var baseSource = BaseSource();
        var templateSpy = new SpyDataSource();
        var routeSpy = new SpyDataSource();
        var templateProvider = Provider(baseSource, templateSpy);
        var routeProvider = templateProvider with { DataSource = routeSpy };
        var routes = new RecordingRoutes(routeProvider);
        var tracker = new RotatingResolverTracker();
        var factoryCalls = 0;
        var services = new ServiceCollection();

        services.AddSingleton(tracker);

        switch (source)
        {
            case ResolverSource.RegisteredFactory:
                services.AddScoped<ITenantResolver>(sp =>
                {
                    factoryCalls++;

                    return new RotatingTenantResolver(
                        sp.GetRequiredService<RotatingResolverTracker>()
                    );
                });
                break;

            case ResolverSource.RegisteredType:
                services.AddScoped<ITenantResolver, RotatingTenantResolver>();
                break;
        }

        services.AddTorpor(
            templateProvider,
            databaseRouting ? _ => { } : TorporMappings.AddTo,
            options =>
            {
                if (databaseRouting)
                {
                    options.TenantIsolation = TenantIsolation.Database(routes);
                }

                if (source == ResolverSource.OptionsFactory)
                {
                    options.TenantResolver = sp =>
                    {
                        factoryCalls++;

                        return new RotatingTenantResolver(
                            sp.GetRequiredService<RotatingResolverTracker>()
                        );
                    };
                }
            }
        );

        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var firstScope = provider.CreateAsyncScope();
        await using var secondScope = provider.CreateAsyncScope();

        var s1a = firstScope.ServiceProvider.GetRequiredService<ISession>();
        var s1b = firstScope.ServiceProvider.GetService<ISession>()!;
        var s1c = firstScope.ServiceProvider.GetRequiredService<ISession>();
        var s1d = firstScope.ServiceProvider.GetService<ISession>()!;

        var s2a = secondScope.ServiceProvider.GetRequiredService<ISession>();
        var s2b = secondScope.ServiceProvider.GetService<ISession>()!;
        var s2c = secondScope.ServiceProvider.GetRequiredService<ISession>();

        await Assert.That(s1a.TenantIdentifier).IsNotNull();
        var firstTenant = s1a.TenantIdentifier!.Value;

        await Assert.That(s1b).IsSameReferenceAs(s1a);
        await Assert.That(s1c).IsSameReferenceAs(s1a);
        await Assert.That(s1d).IsSameReferenceAs(s1a);
        await Assert.That(s1b.TenantIdentifier).IsEqualTo(firstTenant);
        await Assert.That(s1c.TenantIdentifier).IsEqualTo(firstTenant);
        await Assert.That(s1d.TenantIdentifier).IsEqualTo(firstTenant);

        await Assert.That(s2a).IsNotSameReferenceAs(s1a);
        await Assert.That(s2a.TenantIdentifier).IsNotNull();
        var secondTenant = s2a.TenantIdentifier!.Value;

        await Assert.That(secondTenant).IsNotEqualTo(firstTenant);
        await Assert.That(s2b).IsSameReferenceAs(s2a);
        await Assert.That(s2c).IsSameReferenceAs(s2a);
        await Assert.That(s2b.TenantIdentifier).IsEqualTo(secondTenant);
        await Assert.That(s2c.TenantIdentifier).IsEqualTo(secondTenant);

        await Assert.That(tracker.Created.Count).IsEqualTo(2);
        await Assert.That(tracker.Created[0].Calls).IsEqualTo(1);
        await Assert.That(tracker.Created[1].Calls).IsEqualTo(1);

        if (source != ResolverSource.RegisteredType)
        {
            await Assert.That(factoryCalls).IsEqualTo(2);
        }

        if (databaseRouting)
        {
            await Assert.That(routes.Resolved).IsEquivalentTo([firstTenant, secondTenant]);
        }

        await Assert.That(templateSpy.Opens).IsEqualTo(0);
        await Assert.That(routeSpy.Opens).IsEqualTo(0);
    }

    [Test]
    [Arguments(MissingResolverKind.Unregistered, false)]
    [Arguments(MissingResolverKind.Unregistered, true)]
    [Arguments(MissingResolverKind.RegisteredReturnsNull, false)]
    [Arguments(MissingResolverKind.RegisteredReturnsNull, true)]
    [Arguments(MissingResolverKind.OptionsFactoryReturnsNull, false)]
    [Arguments(MissingResolverKind.OptionsFactoryReturnsNull, true)]
    public async Task MissingResolverFailsBeforeOpeningASession(
        MissingResolverKind kind,
        bool databaseRouting
    )
    {
        await using var baseSource = BaseSource();
        var templateSpy = new SpyDataSource();
        var routeSpy = new SpyDataSource();
        var templateProvider = Provider(baseSource, templateSpy);
        var routeProvider = templateProvider with { DataSource = routeSpy };
        var routes = new RecordingRoutes(routeProvider);
        var services = new ServiceCollection();

        if (kind == MissingResolverKind.RegisteredReturnsNull)
        {
            services.AddScoped<ITenantResolver>(_ => null!);
        }

        services.AddTorpor(
            templateProvider,
            databaseRouting ? _ => { } : TorporMappings.AddTo,
            options =>
            {
                if (databaseRouting)
                {
                    options.TenantIsolation = TenantIsolation.Database(routes);
                }

                if (kind == MissingResolverKind.OptionsFactoryReturnsNull)
                {
                    options.TenantResolver = _ => null!;
                }
            }
        );

        await using var provider = services.BuildServiceProvider(validateScopes: true);

        if (
            kind
            is MissingResolverKind.RegisteredReturnsNull
                or MissingResolverKind.OptionsFactoryReturnsNull
        )
        {
            await Assert
                .That(provider.GetRequiredService<SessionFactory>().RequiresTenant)
                .IsTrue();
        }

        await using var scope = provider.CreateAsyncScope();

        var expectedFragment =
            kind == MissingResolverKind.OptionsFactoryReturnsNull
                ? "valid tenant"
                : "ITenantResolver";

        await Assert
            .That(() => scope.ServiceProvider.GetRequiredService<ISession>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining(expectedFragment);

        await Assert.That(routes.Resolved).IsEmpty();
        await Assert.That(templateSpy.CreatedConnections).IsEqualTo(0);
        await Assert.That(templateSpy.Opens).IsEqualTo(0);
        await Assert.That(routeSpy.CreatedConnections).IsEqualTo(0);
        await Assert.That(routeSpy.Opens).IsEqualTo(0);
    }

    [Test]
    [Arguments(ResolverSource.RegisteredFactory, false)]
    [Arguments(ResolverSource.RegisteredFactory, true)]
    [Arguments(ResolverSource.RegisteredType, false)]
    [Arguments(ResolverSource.RegisteredType, true)]
    [Arguments(ResolverSource.OptionsFactory, false)]
    [Arguments(ResolverSource.OptionsFactory, true)]
    public async Task MissingTenantFailsBeforeOpeningASessionAndDoesNotAffectOtherScopes(
        ResolverSource source,
        bool databaseRouting
    )
    {
        await using var baseSource = BaseSource();
        var templateSpy = new SpyDataSource();
        var routeSpy = new SpyDataSource();
        var templateProvider = Provider(baseSource, templateSpy);
        var routeProvider = templateProvider with { DataSource = routeSpy };
        var routes = new RecordingRoutes(routeProvider);
        var tracker = new ResolverTracker();
        var services = new ServiceCollection();

        services.AddSingleton(tracker);
        services.AddScoped<ScopeContext>();

        switch (source)
        {
            case ResolverSource.RegisteredFactory:
                services.AddScoped<ITenantResolver>(sp => new ContextTenantResolver(
                    sp.GetRequiredService<ScopeContext>(),
                    tracker
                ));
                break;

            case ResolverSource.RegisteredType:
                services.AddScoped<ITenantResolver, ContextTenantResolver>();
                break;
        }

        services.AddTorpor(
            templateProvider,
            databaseRouting ? _ => { } : TorporMappings.AddTo,
            options =>
            {
                if (databaseRouting)
                {
                    options.TenantIsolation = TenantIsolation.Database(routes);
                }

                if (source == ResolverSource.OptionsFactory)
                {
                    options.TenantResolver = sp => new ContextTenantResolver(
                        sp.GetRequiredService<ScopeContext>(),
                        tracker
                    );
                }
            }
        );

        await using var provider = services.BuildServiceProvider(validateScopes: true);

        await Assert.That(provider.GetRequiredService<SessionFactory>().RequiresTenant).IsTrue();
        await Assert.That(tracker.Created).IsEmpty();

        await using (var missingScope = provider.CreateAsyncScope())
        {
            await Assert
                .That(() => missingScope.ServiceProvider.GetRequiredService<ISession>())
                .ThrowsExactly<InvalidOperationException>()
                .WithMessageContaining("valid tenant");

            await Assert.That(tracker.Created.Count).IsEqualTo(1);
            await Assert.That(tracker.Created[0].Calls).IsEqualTo(1);
            await Assert.That(routes.Resolved).IsEmpty();
            await Assert.That(templateSpy.CreatedConnections).IsEqualTo(0);
            await Assert.That(routeSpy.CreatedConnections).IsEqualTo(0);

            await Assert
                .That(() => missingScope.ServiceProvider.GetRequiredService<ISession>())
                .ThrowsExactly<InvalidOperationException>()
                .WithMessageContaining("valid tenant");

            await Assert.That(routes.Resolved).IsEmpty();
            await Assert.That(templateSpy.CreatedConnections).IsEqualTo(0);
            await Assert.That(routeSpy.CreatedConnections).IsEqualTo(0);
        }

        await using var validScope = provider.CreateAsyncScope();
        var validTenant = TenantIdentifier.From(Guid.NewGuid());

        validScope.ServiceProvider.GetRequiredService<ScopeContext>().Tenant = validTenant;

        var session = validScope.ServiceProvider.GetRequiredService<ISession>();

        await Assert.That(session.TenantIdentifier).IsEqualTo(validTenant);

        if (databaseRouting)
        {
            await Assert.That(routes.Resolved).IsEquivalentTo([validTenant]);
        }

        await Assert.That(templateSpy.Opens).IsEqualTo(0);
        await Assert.That(routeSpy.Opens).IsEqualTo(0);
    }

    [Test]
    [Arguments(ResolverSource.RegisteredFactory, TenancyMode.MappedTenantId, true)]
    [Arguments(ResolverSource.RegisteredFactory, TenancyMode.MappedTenantId, false)]
    [Arguments(ResolverSource.RegisteredFactory, TenancyMode.ColumnIsolation, true)]
    [Arguments(ResolverSource.RegisteredFactory, TenancyMode.ColumnIsolation, false)]
    [Arguments(ResolverSource.RegisteredFactory, TenancyMode.DatabaseRouting, true)]
    [Arguments(ResolverSource.RegisteredFactory, TenancyMode.DatabaseRouting, false)]
    [Arguments(ResolverSource.RegisteredType, TenancyMode.MappedTenantId, true)]
    [Arguments(ResolverSource.RegisteredType, TenancyMode.MappedTenantId, false)]
    [Arguments(ResolverSource.RegisteredType, TenancyMode.ColumnIsolation, true)]
    [Arguments(ResolverSource.RegisteredType, TenancyMode.ColumnIsolation, false)]
    [Arguments(ResolverSource.RegisteredType, TenancyMode.DatabaseRouting, true)]
    [Arguments(ResolverSource.RegisteredType, TenancyMode.DatabaseRouting, false)]
    [Arguments(ResolverSource.OptionsFactory, TenancyMode.MappedTenantId, true)]
    [Arguments(ResolverSource.OptionsFactory, TenancyMode.MappedTenantId, false)]
    [Arguments(ResolverSource.OptionsFactory, TenancyMode.ColumnIsolation, true)]
    [Arguments(ResolverSource.OptionsFactory, TenancyMode.ColumnIsolation, false)]
    [Arguments(ResolverSource.OptionsFactory, TenancyMode.DatabaseRouting, true)]
    [Arguments(ResolverSource.OptionsFactory, TenancyMode.DatabaseRouting, false)]
    public async Task RootProviderResolutionIsRefusedBeforeResolvingTheTenant(
        ResolverSource source,
        TenancyMode mode,
        bool validateScopes
    )
    {
        await using var baseSource = BaseSource();
        var templateSpy = new SpyDataSource();
        var routeSpy = new SpyDataSource();
        var templateProvider = Provider(baseSource, templateSpy);
        var routeProvider = templateProvider with { DataSource = routeSpy };
        var routes = new RecordingRoutes(routeProvider);
        var counter = new ActivationCounter();
        var services = new ServiceCollection();

        services.AddSingleton(counter);

        switch (source)
        {
            case ResolverSource.RegisteredFactory:
                services.AddScoped<ITenantResolver>(sp => new CountingResolver(
                    sp.GetRequiredService<ActivationCounter>()
                ));
                break;

            case ResolverSource.RegisteredType:
                services.AddScoped<ITenantResolver, CountingResolver>();
                break;
        }

        services.AddTorpor(
            templateProvider,
            mode == TenancyMode.MappedTenantId ? TorporMappings.AddTo : _ => { },
            options =>
            {
                options.ValidateScopes = validateScopes;

                if (mode == TenancyMode.ColumnIsolation)
                {
                    options.TenantIsolation = TenantIsolation.Column;
                }
                else if (mode == TenancyMode.DatabaseRouting)
                {
                    options.TenantIsolation = TenantIsolation.Database(routes);
                }

                if (source == ResolverSource.OptionsFactory)
                {
                    options.TenantResolver = sp => new CountingResolver(
                        sp.GetRequiredService<ActivationCounter>()
                    );
                }
            }
        );

        await using var provider = services.BuildServiceProvider(validateScopes: false);

        await Assert.That(provider.GetRequiredService<SessionFactory>().RequiresTenant).IsTrue();

        await Assert
            .That(() => provider.GetRequiredService<ISession>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("root provider");

        await Assert.That(counter.Activations).IsEqualTo(0);
        await Assert.That(counter.ResolveCalls).IsEqualTo(0);
        await Assert.That(routes.Resolved).IsEmpty();
        await Assert.That(templateSpy.CreatedConnections).IsEqualTo(0);
        await Assert.That(routeSpy.CreatedConnections).IsEqualTo(0);

        await using var scope = provider.CreateAsyncScope();
        var session = scope.ServiceProvider.GetRequiredService<ISession>();

        await Assert.That(session.TenantIdentifier).IsNotNull();
        await Assert.That(session.TenantIdentifier!.Value.IsValid).IsTrue();
        await Assert.That(counter.Activations).IsEqualTo(1);
        await Assert.That(counter.ResolveCalls).IsEqualTo(1);

        if (mode == TenancyMode.DatabaseRouting)
        {
            await Assert.That(routes.Resolved).IsEquivalentTo([session.TenantIdentifier.Value]);
        }
    }

    private static NpgsqlDataSource BaseSource() =>
        new NpgsqlSlimDataSourceBuilder("Host=localhost").Build();

    private static DatabaseProvider Provider(
        NpgsqlDataSource baseSource,
        DbDataSource dataSource
    ) =>
        NpgsqlProvider.Create(baseSource) with
        {
            DataSource = dataSource,
            WriteBatching = WriteBatching.None,
        };

    private sealed class ScopeContext
    {
        public TenantIdentifier Tenant { get; set; }
    }

    private sealed class ResolverTracker
    {
        public List<ContextTenantResolver> Created { get; } = [];
    }

    private sealed class ContextTenantResolver : ITenantResolver
    {
        private readonly ScopeContext _context;

        public ContextTenantResolver(ScopeContext context, ResolverTracker tracker)
        {
            _context = context;
            tracker.Created.Add(this);
        }

        public int Calls { get; private set; }

        public TenantIdentifier ResolveTenant()
        {
            Calls++;

            return _context.Tenant;
        }
    }

    private sealed class RotatingResolverTracker
    {
        public List<RotatingTenantResolver> Created { get; } = [];
    }

    private sealed class RotatingTenantResolver : ITenantResolver
    {
        public RotatingTenantResolver(RotatingResolverTracker tracker)
        {
            tracker.Created.Add(this);
        }

        public int Calls { get; private set; }

        public TenantIdentifier ResolveTenant()
        {
            Calls++;

            return TenantIdentifier.From(Guid.NewGuid());
        }
    }

    private sealed class ActivationCounter
    {
        public int Activations { get; set; }
        public int ResolveCalls { get; set; }
    }

    private sealed class CountingResolver : ITenantResolver
    {
        private readonly ActivationCounter _counter;

        public CountingResolver(ActivationCounter counter)
        {
            _counter = counter;
            _counter.Activations++;
        }

        public TenantIdentifier ResolveTenant()
        {
            _counter.ResolveCalls++;

            return TenantIdentifier.From(Guid.NewGuid());
        }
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

    /// <summary>A data source whose connection creations and opens are counted without I/O.</summary>
    private sealed class SpyDataSource : DbDataSource
    {
        private int _createdConnections;
        private int _opens;

        public int CreatedConnections => Volatile.Read(ref _createdConnections);
        public int Opens => Volatile.Read(ref _opens);

        public override string ConnectionString => "spy";

        protected override DbConnection CreateDbConnection()
        {
            Interlocked.Increment(ref _createdConnections);

            return new SpyConnection(this);
        }

        public void RecordOpen() => Interlocked.Increment(ref _opens);
    }

    private sealed class SpyConnection(SpyDataSource source) : DbConnection
    {
        private ConnectionState _state = ConnectionState.Closed;

        [AllowNull]
        public override string ConnectionString { get; set; } = "spy";

        public override string Database => "spy";

        public override string DataSource => "spy";

        public override string ServerVersion => "0";

        public override ConnectionState State => _state;

        public override void ChangeDatabase(string databaseName) { }

        public override void Open()
        {
            source.RecordOpen();
            _state = ConnectionState.Open;
        }

        public override void Close() => _state = ConnectionState.Closed;

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) =>
            throw new NotSupportedException();

        protected override DbCommand CreateDbCommand() => throw new NotSupportedException();
    }
}
