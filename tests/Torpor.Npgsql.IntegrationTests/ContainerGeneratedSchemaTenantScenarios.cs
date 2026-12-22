using Torpor.Npgsql.Scenarios.Tenancy;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Runs every scenario of <see cref="TenantScenarios"/> on the generated schema.</summary>
[InheritsTests]
[ClassDataSource<GeneratedSchemaContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerGeneratedSchemaTenantScenarios(GeneratedSchemaContainer database)
    : TenantScenarios(database);
