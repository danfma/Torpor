using Torpor.Npgsql.Scenarios.Stateless;

namespace Torpor.Npgsql.AotTests;

/// <summary>The identical stateless tenant-scoped scenarios as a native executable.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentStatelessTenantScenarios(EnvironmentDatabase database)
    : StatelessTenantScenarios(database);
