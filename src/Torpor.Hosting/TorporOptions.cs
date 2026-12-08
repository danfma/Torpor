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
    /// even with None; Column also requires one for catalogs containing only global mappings.
    /// </summary>
    public TenantIsolation TenantIsolation { get; set; } = TenantIsolation.None;
}
