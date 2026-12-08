using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using Torpor.Sql.Providers;

namespace Torpor.Sessions.MultiTenancy;

/// <summary>
/// An immutable registry of database routes: the long-lived provider of each known tenant. Unknown
/// tenants are refused; there is no default route.
/// </summary>
/// <remarks>
/// The application builds it from its trusted configuration, owns every provider's data source and
/// disposes them after the last session. Rotating or evicting a route means building another
/// registry (and factory); an application that must change routes while running implements
/// <see cref="IMultiTenancyConnectionProvider"/> itself. Thread-safe.
/// </remarks>
public sealed class TenantRoutes : IMultiTenancyConnectionProvider
{
    private readonly FrozenDictionary<TenantIdentifier, DatabaseProvider> _routes;

    private TenantRoutes(FrozenDictionary<TenantIdentifier, DatabaseProvider> routes) =>
        _routes = routes;

    /// <inheritdoc />
    public DatabaseProvider ResolveProvider(TenantIdentifier tenant) =>
        _routes.TryGetValue(tenant, out var provider)
            ? provider
            : throw new InvalidOperationException(
                $"No database route is registered for tenant {tenant.Value}."
            );

    /// <summary>Builds a registry from the application's tenant-to-provider configuration.</summary>
    /// <param name="routes">
    /// One provider per tenant. All of them must share the same dialect and binder instances, as
    /// they execute one compiled catalog.
    /// </param>
    /// <returns>
    /// The registry; later changes to <paramref name="routes"/> do not reach it. An empty registry
    /// is allowed (an application without tenants yet) and refuses every tenant.
    /// </returns>
    /// <exception cref="ArgumentException">
    /// A tenant is invalid or repeated, a provider is null, or two providers differ in dialect or
    /// binder instance.
    /// </exception>
    public static TenantRoutes From(
        IEnumerable<KeyValuePair<TenantIdentifier, DatabaseProvider>> routes
    )
    {
        ArgumentNullException.ThrowIfNull(routes);

        var registered = new Dictionary<TenantIdentifier, DatabaseProvider>();

        foreach (var (tenant, provider) in routes)
        {
            // Every route is compared with the first one registered (itself, for the first).
            var reference = registered.Count == 0 ? provider : registered.Values.First();

            EnsureRegistrable(tenant, provider, reference);

            if (!registered.TryAdd(tenant, provider))
            {
                throw new ArgumentException(
                    $"Tenant {tenant.Value} has more than one database route.",
                    nameof(routes)
                );
            }
        }

        return new(registered.ToFrozenDictionary());
    }

    private static void EnsureRegistrable(
        TenantIdentifier tenant,
        DatabaseProvider? provider,
        DatabaseProvider? reference
    )
    {
        if (!tenant.IsValid)
        {
            throw new ArgumentException("A database route needs a valid tenant identifier.");
        }

        if (provider is null || reference is null)
        {
            throw new ArgumentException($"The database route of tenant {tenant.Value} is null.");
        }

        if (!provider.ExecutesSqlCompiledFor(reference))
        {
            throw new ArgumentException(
                $"The database route of tenant {tenant.Value} does not share the dialect and binder instances of the other routes."
            );
        }
    }
}
