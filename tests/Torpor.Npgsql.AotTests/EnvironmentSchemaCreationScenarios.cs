using Torpor.Npgsql.Scenarios.SchemaCreation;

namespace Torpor.Npgsql.AotTests;

/// <summary>The identical creation script scenarios as a native executable.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentSchemaCreationScenarios(EnvironmentDatabase database)
    : SchemaCreationScenarios(database);
