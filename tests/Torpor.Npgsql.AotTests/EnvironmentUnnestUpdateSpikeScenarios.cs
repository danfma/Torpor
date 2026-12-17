using Torpor.Npgsql.Scenarios.Spike;

namespace Torpor.Npgsql.AotTests;

/// <summary>The identical <see cref="UnnestUpdateSpikeScenarios"/> proofs compiled and executed as a Native AOT binary.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentUnnestUpdateSpikeScenarios(EnvironmentDatabase database)
    : UnnestUpdateSpikeScenarios(database);
