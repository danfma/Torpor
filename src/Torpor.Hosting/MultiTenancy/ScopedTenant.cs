using System;
using Torpor.Sessions.MultiTenancy;

namespace Torpor.Hosting.MultiTenancy;

/// <summary>
/// The tenant of one dependency-injection scope, resolved once and read by every session the scope
/// opens (ADR-0033, Decision 6), so the sessions of a scope can never see two tenants.
/// </summary>
/// <remarks>
/// It keeps the tenant that was resolved and never a failure: a resolution that throws (the scope's
/// tenant context was not populated yet) leaves it empty, and the next resolution in the same scope
/// asks the resolver again. It must be registered scoped; scopes are resolved one service at a time
/// by the container, which is the only synchronization it needs.
/// </remarks>
internal sealed class ScopedTenant
{
    private TenantIdentifier? _resolved;

    /// <summary>Gets the tenant of the scope, asking the resolver only until it has one.</summary>
    /// <param name="resolver">The resolver Torpor owns.</param>
    /// <param name="scope">The scope's service provider.</param>
    /// <returns>The valid tenant of the scope.</returns>
    /// <exception cref="InvalidOperationException">The resolver has no valid tenant for the scope.</exception>
    public TenantIdentifier In(OwnedTenantResolver resolver, IServiceProvider scope) =>
        _resolved ??= resolver.ResolveTenant(scope);
}
