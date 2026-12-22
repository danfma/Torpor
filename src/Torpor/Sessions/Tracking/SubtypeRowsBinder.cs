using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Queries;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// Binds what follows the key in a select of one table-per-hierarchy subtype: the discriminator
/// values, then the tenant (ADR-0034, §4.2).
/// </summary>
internal sealed class SubtypeRowsBinder(DiscriminatorFilter filter, ITenantBinder tenant)
    : ICollectionScopeBinder
{
    public void BindScope(ParameterSink sink)
    {
        filter.Bind(sink);
        tenant.BindTenant(sink);
    }
}
