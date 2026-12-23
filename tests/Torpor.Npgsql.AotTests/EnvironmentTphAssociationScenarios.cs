using Torpor.Npgsql.Scenarios.Inheritance.Associations;

namespace Torpor.Npgsql.AotTests;

/// <summary>Runs every scenario of <see cref="TphAssociationScenarios"/> as Native AOT against <c>TORPOR_TEST_PG</c>.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentTphAssociationScenarios(EnvironmentDatabase database)
    : TphAssociationScenarios(database);
