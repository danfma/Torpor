using Torpor.Npgsql.Scenarios.ElementCollections;

namespace Torpor.Npgsql.AotTests;

/// <summary>The scenarios of <see cref="ElementCollectionScenarios"/> on the generated schema, as a native executable.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<ScriptedEnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentGeneratedSchemaElementCollectionScenarios(
    ScriptedEnvironmentDatabase database
) : ElementCollectionScenarios(database);
