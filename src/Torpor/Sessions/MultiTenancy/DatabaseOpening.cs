using System;
using Torpor.Sessions.Writes;
using Torpor.Sql.Providers;

namespace Torpor.Sessions.MultiTenancy;

/// <summary>
/// Opens each tenant session on the provider its route resolves to (ADR-0013, Decision 2). The
/// factory's provider is the compilation template and serves only explicit global sessions.
/// </summary>
internal sealed class DatabaseOpening(
    DatabaseProvider template,
    WriteExecutionFactory templateExecutions,
    IMultiTenancyConnectionProvider routes
) : SessionOpeningPolicy(template, templateExecutions)
{
    public override bool RequiresTenant => true;

    public override void EnsureAcceptsSuppliedConnection() =>
        throw new InvalidOperationException(
            "The factory cannot use a supplied connection with TenantIsolation.Database: a supplied connection bypasses the tenant's route."
        );

    public override SessionOpening OpenWithoutTenant() =>
        throw new InvalidOperationException(
            "A tenant is required to select a database route. Use OpenSession(tenant) or an explicit TenantScope.Global."
        );

    public override SessionOpening OpenForTenant(TenantIdentifier tenant)
    {
        EnsureValid(tenant);

        var route = CompatibleRoute(tenant);

        // Probed once per route provider (a weak-key memo), on a connection that is never opened.
        return new(tenant, route, WriteExecutionFactory.Create(route));
    }

    /// <summary>
    /// Refused: the factory's provider is only the template, not where tenant sessions run
    /// (ADR-0029, Decision 7).
    /// </summary>
    public override DatabaseProvider SchemaProvider() =>
        throw new InvalidOperationException(
            "The factory routes each tenant to its own database or schema (TenantIsolation.Database), and its own provider is only the compilation template: validate each route with ValidateSchemaAsync(tenant)."
        );

    /// <summary>The tenant's route, resolved and checked as <see cref="OpenForTenant"/> does.</summary>
    public override DatabaseProvider SchemaProvider(TenantIdentifier tenant)
    {
        EnsureValid(tenant);

        return CompatibleRoute(tenant);
    }

    /// <summary>
    /// The route's provider, refused unless it renders and binds exactly as the template the shared
    /// catalog was compiled for: the same dialect and binder instances, not merely equal types.
    /// </summary>
    private DatabaseProvider CompatibleRoute(TenantIdentifier tenant)
    {
        var route = routes.ResolveProvider(tenant)
            ?? throw new InvalidOperationException(
                $"No database route was resolved for tenant {tenant.Value}. There is no fallback provider."
            );

        if (!route.ExecutesSqlCompiledFor(Provider))
        {
            throw new InvalidOperationException(
                $"The database route of tenant {tenant.Value} does not use the dialect and binder instances of the factory's provider, which the shared mappings were compiled for."
            );
        }

        return route;
    }
}
