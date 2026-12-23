using Torpor.Npgsql.Scenarios.Albums;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Runs every scenario of <see cref="AlbumScenarios"/> on the generated schema.</summary>
[InheritsTests]
[ClassDataSource<GeneratedSchemaContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerGeneratedSchemaAlbumScenarios(GeneratedSchemaContainer database)
    : AlbumScenarios(database);
