using Torpor.Npgsql.Scenarios.SchemaValidation;

namespace Torpor.Npgsql.AotTests;

/// <summary>The identical schema validation scenarios as a native executable.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentSchemaValidationScenarios(EnvironmentDatabase database)
    : SchemaValidationScenarios(database);
