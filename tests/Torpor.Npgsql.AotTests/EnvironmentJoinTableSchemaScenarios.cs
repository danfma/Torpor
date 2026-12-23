using Torpor.Npgsql.Scenarios.SchemaCreation;

namespace Torpor.Npgsql.AotTests;

/// <summary>The identical join table scenarios of the script as a native executable.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentJoinTableSchemaScenarios(EnvironmentDatabase database)
    : JoinTableSchemaScenarios(database);
