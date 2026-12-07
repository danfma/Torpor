using Torpor.Npgsql.Scenarios.Tenancy;

namespace Torpor.Npgsql.AotTests;

/// <summary>The identical column-isolation scenarios as a native executable.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentTenantScenarios(EnvironmentDatabase database)
    : TenantScenarios(database);
