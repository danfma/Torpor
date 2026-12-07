using Torpor.Sessions.Writes;
using Torpor.Sql.Providers;

namespace Torpor.Sessions.MultiTenancy;

/// <summary>The fixed scope and execution services selected before constructing a session.</summary>
internal readonly record struct SessionOpening(
    TenantIdentifier? Tenant,
    DatabaseProvider Provider,
    WriteExecutionFactory WriteExecutions
);
