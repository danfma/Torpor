using Torpor.Npgsql.Scenarios.Identifiers;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Runs every scenario of <see cref="Uuidv7Scenarios"/> under JIT against a Testcontainers PostgreSQL.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerUuidv7Scenarios(PostgresContainer database)
    : Uuidv7Scenarios(database);
