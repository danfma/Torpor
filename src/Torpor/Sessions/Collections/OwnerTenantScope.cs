using Torpor.Sessions.MultiTenancy;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Collections;

/// <summary>
/// The scope of a many-to-many select: the tenant of the owner's side, since a link belongs to it
/// even when the target is global (ADR-0035, Decision 4). A subtype target binds its discriminator
/// values before it (ADR-0034, §4.2).
/// </summary>
internal sealed class OwnerTenantScope(ITenantBinder owner, DiscriminatorFilter? target)
    : ICollectionScopeBinder
{
    public void BindScope(ParameterSink sink)
    {
        if (target is null)
        {
            owner.BindTenant(sink);
        }
        else
        {
            target.BindScope(sink, owner);
        }
    }
}
