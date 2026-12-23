using Torpor.Npgsql.Scenarios.SchemaCreation;

namespace Torpor.Npgsql.AotTests;

/// <summary>The scenarios of <see cref="GeneratedSchemaScenarios"/> on the generated schema, as a native executable.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<ScriptedEnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentGeneratedSchemaScenarios(ScriptedEnvironmentDatabase database)
    : GeneratedSchemaScenarios(database);
