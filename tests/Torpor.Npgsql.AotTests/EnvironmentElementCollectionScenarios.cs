using Torpor.Npgsql.Scenarios.ElementCollections;

namespace Torpor.Npgsql.AotTests;

/// <summary>Runs every scenario of <see cref="ElementCollectionScenarios"/> as Native AOT against <c>TORPOR_TEST_PG</c>.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentElementCollectionScenarios(EnvironmentDatabase database)
    : ElementCollectionScenarios(database);
