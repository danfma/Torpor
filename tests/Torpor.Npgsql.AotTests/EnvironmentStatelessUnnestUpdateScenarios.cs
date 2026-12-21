using Torpor.Npgsql.Scenarios.Stateless;

namespace Torpor.Npgsql.AotTests;

/// <summary>The identical unnest <c>UpdateMultiple</c> scenarios as a native executable.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentStatelessUnnestUpdateScenarios(EnvironmentDatabase database)
    : StatelessUnnestUpdateScenarios(database);
