using Torpor.Npgsql.Scenarios.Inheritance.Mapped;

namespace Torpor.Npgsql.AotTests;

/// <summary>Runs every scenario of <see cref="TphContextScenarios"/> as Native AOT against <c>TORPOR_TEST_PG</c>.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentTphContextScenarios(EnvironmentDatabase database)
    : TphContextScenarios(database);
