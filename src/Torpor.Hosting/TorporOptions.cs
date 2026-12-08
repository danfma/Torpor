using System;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;

namespace Torpor.Hosting;

/// <summary>Controls sessions opened by the hosting integration.</summary>
public sealed class TorporOptions
{
    /// <summary>
    /// Gets or sets whether mappings are compiled and verified when the host starts. The default is
    /// <see langword="true"/>.
    /// </summary>
    public bool ValidateMappingsOnStart { get; set; } = true;

    /// <summary>
    /// Gets or sets whether resolving a session from the root provider is rejected. The default is
    /// <see langword="true"/>.
    /// Tenant-enabled factories always reject root resolution, even when this option is false.
    /// </summary>
    public bool ValidateScopes { get; set; } = true;

    /// <summary>Gets or sets the flush mode assigned to each newly opened scoped session.</summary>
    public FlushMode DefaultFlushMode { get; set; } = FlushMode.Auto;

    /// <summary>
    /// Gets or sets isolation passed to the session factory. TenantId mappings require a tenant
    /// even with None; Column also requires one for catalogs containing only global mappings;
    /// <c>TenantIsolation.Database(registry)</c> routes each scope's session to its tenant's
    /// provider, and the provider given to AddTorpor is then only the compilation template and the
    /// provider of explicit global sessions.
    /// </summary>
    public TenantIsolation TenantIsolation { get; set; } = TenantIsolation.None;

    /// <summary>
    /// Gets or sets a factory of the tenant connection provider, for database (or schema) routing
    /// whose routes come from the container. Setting it selects
    /// <see cref="MultiTenancyStrategy.Database"/>; leave <see cref="TenantIsolation"/> at None.
    /// A registry that exists before the container is built needs no factory: assign
    /// <c>TenantIsolation.Database(registry)</c> to <see cref="TenantIsolation"/> instead.
    /// </summary>
    /// <remarks>
    /// Called once, when the singleton session factory is created (at host start with
    /// <see cref="ValidateMappingsOnStart"/>), with the root services. It builds the registry only:
    /// no route is resolved and no tenant database is contacted then. The services it receives
    /// refuse <see cref="ITenantResolver"/> and <see cref="ISession"/> (also as an enumerable) and
    /// the scope factory; each session's tenant reaches the registry as the argument of
    /// <c>ResolveProvider</c>. That guards against the obvious mistakes only: a concrete resolver
    /// type, or a singleton that itself depends on a scoped service, is not detected here, so
    /// build the container with scope validation.
    /// </remarks>
    public Func<
        IServiceProvider,
        IMultiTenancyConnectionProvider
    >? TenantConnectionProvider { get; set; }
}
