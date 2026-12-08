using Torpor.Sessions.Writes;
using Torpor.Sql.Providers;

namespace Torpor.Sessions.MultiTenancy;

/// <summary>The fixed scope and execution services selected before constructing a session.</summary>
/// <remarks>
/// Provider and WriteExecutions belong to this result because a routed opening selects the tenant's
/// provider and the write execution factory probed for that provider, not the factory's template.
/// </remarks>
internal readonly record struct SessionOpening(
    TenantIdentifier? Tenant,
    DatabaseProvider Provider,
    WriteExecutionFactory WriteExecutions
);
