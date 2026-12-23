using Torpor.Sessions.MultiTenancy;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Collections;

/// <summary>
/// The scope of a many-to-many select: the tenant of the owner's side, since a link belongs to it
/// even when the target is global (ADR-0035, Decision 4).
/// </summary>
internal sealed class OwnerTenantScope(ITenantBinder owner) : ICollectionScopeBinder
{
    public void BindScope(ParameterSink sink) => owner.BindTenant(sink);
}
