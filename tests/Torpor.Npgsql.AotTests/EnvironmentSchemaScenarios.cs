using Torpor.Npgsql.Scenarios.Modules;

namespace Torpor.Npgsql.AotTests;

/// <summary>Runs every scenario of <see cref="SchemaScenarios"/> as Native AOT against <c>TORPOR_TEST_PG</c>.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentSchemaScenarios(EnvironmentDatabase database)
    : SchemaScenarios(database);
