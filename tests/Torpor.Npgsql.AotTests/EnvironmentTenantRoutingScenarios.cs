using Torpor.Npgsql.Scenarios.Tenancy.Routing;

namespace Torpor.Npgsql.AotTests;

/// <summary>The identical database and schema routing scenarios as a native executable.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentTenantRoutingScenarios(EnvironmentDatabase database)
    : TenantRoutingScenarios(database);
