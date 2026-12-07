using System;
using Torpor.Sessions.MultiTenancy;

namespace Ordering.App;

/// <summary>The worker's already-authorized job context, populated before session resolution.</summary>
public sealed class ScopedTenant : ITenantResolver
{
    private TenantIdentifier? _tenant;

    public void Authorize(TenantIdentifier tenant)
    {
        if (tenant.Value == Guid.Empty || _tenant is not null)
        {
            throw new InvalidOperationException(
                "A scoped tenant must be valid and can be assigned only once."
            );
        }

        _tenant = tenant;
    }

    public TenantIdentifier ResolveTenant() =>
        _tenant
        ?? throw new InvalidOperationException("No authorized job tenant exists in this scope.");
}
