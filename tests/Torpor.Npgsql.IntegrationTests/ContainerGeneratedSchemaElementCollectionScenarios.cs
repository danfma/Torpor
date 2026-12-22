using Torpor.Npgsql.Scenarios.ElementCollections;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Runs every scenario of <see cref="ElementCollectionScenarios"/> on the generated schema.</summary>
[InheritsTests]
[ClassDataSource<GeneratedSchemaContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerGeneratedSchemaElementCollectionScenarios(
    GeneratedSchemaContainer database
) : ElementCollectionScenarios(database);
