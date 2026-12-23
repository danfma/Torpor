using Torpor.Npgsql.Scenarios.Albums;

namespace Torpor.Npgsql.AotTests;

/// <summary>The scenarios of <see cref="AlbumScenarios"/> on the generated schema, as a native executable.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<ScriptedEnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentGeneratedSchemaAlbumScenarios(ScriptedEnvironmentDatabase database)
    : AlbumScenarios(database);
