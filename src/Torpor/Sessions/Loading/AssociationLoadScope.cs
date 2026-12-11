using Torpor.Sessions.Associations;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Loading;

/// <summary>What one load of an association, by <c>Initialize</c> or by a query's fetch, takes from its session.</summary>
/// <remarks>
/// A class, so the visitors and the fetch of one call share it instead of copying it.
/// </remarks>
/// <param name="Trackers">The session's trackers.</param>
/// <param name="Targets">What reads the targets of references.</param>
/// <param name="Loaders">The loaders of the owners' entity type, whose collection fetches the load uses.</param>
/// <param name="InUserTransaction">Whether the user's transaction is active, which decides staging.</param>
/// <param name="Tenant">The tenant of the session, for messages.</param>
internal sealed record AssociationLoadScope(
    EntityTrackers Trackers,
    IReferenceTargets Targets,
    AssociationLoaders Loaders,
    bool InUserTransaction,
    MultiTenancy.TenantIdentifier? Tenant
)
{
    /// <summary>Gets the associations of the owners' entity type.</summary>
    public EntityAssociations Associations => Loaders.Associations;

    /// <summary>Opens the call's staging: outside an explicit transaction the rows are staged and published or dropped as one.</summary>
    public CallStaging? Staging() => InUserTransaction ? null : new CallStaging();
}
