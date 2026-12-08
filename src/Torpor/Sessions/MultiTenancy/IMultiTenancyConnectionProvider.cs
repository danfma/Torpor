using System;
using Torpor.Sql.Providers;

namespace Torpor.Sessions.MultiTenancy;

/// <summary>Translates an authorized tenant into the database provider of its route.</summary>
/// <remarks>
/// <para>
/// Called once when a tenant session opens, never again for that session, and never for an explicit
/// global session. Synchronous and I/O-free: answer from a registry of long-lived, application-owned
/// providers (one data source, and so one pool, per database or schema). Implementations must be
/// thread-safe. Neither the factory nor the session disposes a route's data source: the application
/// bounds the registry and drains sessions before it evicts a route.
/// </para>
/// <para>
/// Throw for a tenant without a route; there is no fallback to the factory's provider. The
/// exception reaches the caller of <c>OpenSession</c> unchanged, before any connection is created.
/// Every route must share the dialect and binder <em>instances</em> of the factory's provider,
/// since all routes execute the SQL compiled once for it; batching and the failure classifier may
/// differ per route. Never build a connection string from a caller's tenant input.
/// </para>
/// </remarks>
public interface IMultiTenancyConnectionProvider
{
    /// <summary>Gets the provider of the tenant's route.</summary>
    /// <param name="tenant">A valid tenant.</param>
    /// <returns>The route's long-lived provider.</returns>
    /// <exception cref="InvalidOperationException">No route exists for the tenant.</exception>
    DatabaseProvider ResolveProvider(TenantIdentifier tenant);
}
