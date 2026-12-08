using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sql.Providers;
using Torpor.Tests.Sql.Syntax;

namespace Torpor.Tests.Sessions;

/// <summary>The immutable route registry: a trusted lookup that never falls back.</summary>
public sealed class TenantRoutesTests
{
    private static readonly NoopBinder Binder = new();

    [Test]
    public async Task ResolvesTheRegisteredProviderInstance()
    {
        var tenant = TenantIdentifier.From(Guid.NewGuid());
        var provider = Provider(new());
        var routes = TenantRoutes.From([new(tenant, provider)]);

        await Assert.That(routes.ResolveProvider(tenant)).IsSameReferenceAs(provider);
    }

    [Test]
    public async Task UnknownTenantThrowsAndCreatesNoConnection()
    {
        var driver = new ScriptedDriver();

        var routes = TenantRoutes.From([
            new(TenantIdentifier.From(Guid.NewGuid()), Provider(driver)),
        ]);

        var stranger = TenantIdentifier.From(Guid.NewGuid());

        var factory = SessionFactory.Create(
            Provider(new()),
            _ => { },
            TenantIsolation.Database(routes)
        );

        await Assert
            .That(() => routes.ResolveProvider(stranger))
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("No database route");

        await Assert
            .That(() => factory.OpenSession(stranger))
            .ThrowsExactly<InvalidOperationException>();

        await Assert
            .That(() => routes.ResolveProvider(default))
            .ThrowsExactly<InvalidOperationException>();

        await Assert.That(driver.ConnectionsCreated).IsEqualTo(0);
    }

    [Test]
    public async Task ARegistryCopiesItsRoutes()
    {
        var tenant = TenantIdentifier.From(Guid.NewGuid());
        var late = TenantIdentifier.From(Guid.NewGuid());

        var source = new Dictionary<TenantIdentifier, DatabaseProvider>
        {
            [tenant] = Provider(new()),
        };

        var routes = TenantRoutes.From(source);

        source[late] = Provider(new());

        await Assert
            .That(() => routes.ResolveProvider(late))
            .ThrowsExactly<InvalidOperationException>();
    }

    [Test]
    public async Task InvalidRegistrationsAreRefusedWhenTheRegistryIsBuilt()
    {
        var tenant = TenantIdentifier.From(Guid.NewGuid());
        var other = TenantIdentifier.From(Guid.NewGuid());
        var provider = Provider(new());

        var anotherDialect = new DatabaseProvider(
            new QuotingDialect(name => name),
            Binder,
            new ScriptedDataSource(new())
        );

        var anotherBinder = provider with { Binder = new NoopBinder() };

        await Assert.That(() => TenantRoutes.From(null!)).ThrowsExactly<ArgumentNullException>();

        await Assert
            .That(() => TenantRoutes.From([new(default, provider)]))
            .ThrowsExactly<ArgumentException>();

        await Assert
            .That(() => TenantRoutes.From([new(tenant, null!)]))
            .ThrowsExactly<ArgumentException>();

        await Assert
            .That(() => TenantRoutes.From([new(tenant, provider), new(tenant, Provider(new()))]))
            .ThrowsExactly<ArgumentException>();

        await Assert
            .That(() => TenantRoutes.From([new(tenant, provider), new(other, anotherDialect)]))
            .ThrowsExactly<ArgumentException>();

        await Assert
            .That(() => TenantRoutes.From([new(tenant, provider), new(other, anotherBinder)]))
            .ThrowsExactly<ArgumentException>();
    }

    private static DatabaseProvider Provider(ScriptedDriver driver) =>
        new(PostgreSqlDialect.Instance, Binder, new ScriptedDataSource(driver));
}
