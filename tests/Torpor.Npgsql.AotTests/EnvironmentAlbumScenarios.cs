using Torpor.Npgsql.Scenarios.Albums;

namespace Torpor.Npgsql.AotTests;

/// <summary>Runs every scenario of <see cref="AlbumScenarios"/> as Native AOT against <c>TORPOR_TEST_PG</c>.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentAlbumScenarios(EnvironmentDatabase database)
    : AlbumScenarios(database);
