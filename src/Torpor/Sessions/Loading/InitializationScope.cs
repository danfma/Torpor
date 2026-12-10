using Torpor.Sessions.Associations;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Loading;

/// <summary>What one <c>Initialize</c> call takes from its session.</summary>
/// <param name="Trackers">The session's trackers.</param>
/// <param name="Targets">The reader of the references' targets.</param>
/// <param name="Loaders">The loaders of the owners' entity type, whose collection fetches the call uses.</param>
/// <param name="Associations">The associations of the owners' entity type.</param>
/// <param name="InUserTransaction">Whether the user's transaction is active, which decides staging.</param>
/// <param name="Tenant">The tenant of the session, for messages.</param>
internal readonly record struct InitializationScope(
    EntityTrackers Trackers,
    ReferenceTargetsReader Targets,
    AssociationLoaders Loaders,
    EntityAssociations Associations,
    bool InUserTransaction,
    MultiTenancy.TenantIdentifier? Tenant
)
{
    /// <summary>Opens the call's staging: outside an explicit transaction the rows are staged and published or dropped as one.</summary>
    public CallStaging? Staging() => InUserTransaction ? null : new CallStaging();
}
