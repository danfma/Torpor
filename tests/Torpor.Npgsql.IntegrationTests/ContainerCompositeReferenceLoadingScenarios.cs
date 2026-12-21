using Torpor.Npgsql.Scenarios.CompositeKeys;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Runs every scenario of <see cref="CompositeReferenceLoadingScenarios"/> under JIT against a Testcontainers PostgreSQL.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerCompositeReferenceLoadingScenarios(PostgresContainer database)
    : CompositeReferenceLoadingScenarios(database);
