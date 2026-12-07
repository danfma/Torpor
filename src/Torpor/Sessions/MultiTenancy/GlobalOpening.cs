using System;
using Torpor.Sessions.Writes;
using Torpor.Sql.Providers;

namespace Torpor.Sessions.MultiTenancy;

internal sealed class GlobalOpening(
    DatabaseProvider provider,
    WriteExecutionFactory writeExecutions
) : SessionOpeningPolicy(provider, writeExecutions)
{
    public override bool RequiresTenant => false;

    public override SessionOpening OpenWithoutTenant() => OpenGlobal();

    public override SessionOpening OpenForTenant(TenantIdentifier tenant)
    {
        EnsureValid(tenant);

        throw new InvalidOperationException("This factory has no tenant isolation mechanism.");
    }
}
