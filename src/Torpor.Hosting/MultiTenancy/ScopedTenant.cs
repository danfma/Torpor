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
/// asks the resolver again. A resolver that asks the scope for a session while its own tenant is
/// being resolved can never finish (the session needs the tenant the resolver is producing), so that
/// call is refused instead of recursing. The refusal is per scope: each scope has its own holder, so
/// a resolver that opens a child scope and asks that one for a session is not seen (the child's
/// holder asks the resolver again, and so on). It synchronizes itself, so it does not depend on how the
/// container serializes the resolutions of one scope. It must be registered scoped, with the scope's
/// own provider.
/// </remarks>
/// <param name="resolver">The resolver Torpor owns.</param>
/// <param name="scope">The scope's service provider.</param>
internal sealed class ScopedTenant(OwnedTenantResolver resolver, IServiceProvider scope)
{
    private readonly object _gate = new();
    private TenantIdentifier? _resolved;
    private bool _resolving;

    /// <summary>Gets the tenant of the scope, asking the resolver only until it has one.</summary>
    /// <returns>The valid tenant of the scope.</returns>
    /// <exception cref="InvalidOperationException">
    /// The resolver has no valid tenant for the scope, or asked the scope for a session.
    /// </exception>
    public TenantIdentifier Resolve()
    {
        lock (_gate)
        {
            if (_resolved is { } known)
            {
                return known;
            }

            if (_resolving)
            {
                throw new InvalidOperationException(
                    "The tenant resolver of this scope must not resolve a session: a session needs the tenant the resolver is still producing. Resolve the tenant context without ISession or IStatelessSession."
                );
            }

            _resolving = true;

            try
            {
                var tenant = resolver.ResolveTenant(scope);

                _resolved = tenant;

                return tenant;
            }
            finally
            {
                _resolving = false;
            }
        }
    }
}
