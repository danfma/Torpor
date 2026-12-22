using Torpor.Npgsql.Scenarios.Jsonb;

namespace Torpor.Npgsql.AotTests;

/// <summary>Runs every scenario of <see cref="JsonbCriteriaScenarios"/> as a Native AOT executable.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentJsonbCriteriaScenarios(EnvironmentDatabase database)
    : JsonbCriteriaScenarios(database);
