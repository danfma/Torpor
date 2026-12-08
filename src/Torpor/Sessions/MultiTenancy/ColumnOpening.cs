using System;
using Torpor.Sessions.Writes;
using Torpor.Sql.Providers;

namespace Torpor.Sessions.MultiTenancy;

internal sealed class ColumnOpening(
    DatabaseProvider provider,
    WriteExecutionFactory writeExecutions
) : SessionOpeningPolicy(provider, writeExecutions)
{
    public override bool RequiresTenant => true;

    public override SessionOpening OpenWithoutTenant() =>
        throw new InvalidOperationException(
            "A tenant is required. Use OpenSession(tenant) or an explicit TenantScope.Global."
        );

    public override SessionOpening OpenForTenant(TenantIdentifier tenant)
    {
        EnsureValid(tenant);

        return new(tenant, Provider, WriteExecutions);
    }
}
