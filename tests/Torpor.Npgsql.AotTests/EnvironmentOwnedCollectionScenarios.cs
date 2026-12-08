using Torpor.Npgsql.Scenarios.OwnedCollections;

namespace Torpor.Npgsql.AotTests;

/// <summary>Runs every scenario of <see cref="OwnedCollectionScenarios"/> as Native AOT against <c>TORPOR_TEST_PG</c>.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentOwnedCollectionScenarios(EnvironmentDatabase database)
    : OwnedCollectionScenarios(database);
