using Torpor.Npgsql.Scenarios.SchemaCreation;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Runs every scenario of <see cref="GeneratedSchemaScenarios"/> on the generated schema.</summary>
[InheritsTests]
[ClassDataSource<GeneratedSchemaContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerGeneratedSchemaScenarios(GeneratedSchemaContainer database)
    : GeneratedSchemaScenarios(database);
