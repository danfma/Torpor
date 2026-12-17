using Torpor.Npgsql.Scenarios.Stateless;

namespace Torpor.Npgsql.AotTests;

/// <summary>The identical stateless read scenarios as a native executable.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentStatelessReadScenarios(EnvironmentDatabase database)
    : StatelessReadScenarios(database);
