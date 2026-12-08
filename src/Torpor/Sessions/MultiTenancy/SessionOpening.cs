using Torpor.Sessions.Writes;
using Torpor.Sql.Providers;

namespace Torpor.Sessions.MultiTenancy;

/// <summary>The fixed scope and execution services selected before constructing a session.</summary>
/// <remarks>
/// Provider and WriteExecutions deliberately belong to this result: the future routing slice needs
/// an opening policy that selects a different provider and its matching write execution factory.
/// </remarks>
internal readonly record struct SessionOpening(
    TenantIdentifier? Tenant,
    DatabaseProvider Provider,
    WriteExecutionFactory WriteExecutions
);
