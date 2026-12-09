using Torpor.Npgsql.Scenarios.Locking;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Pessimistic locking (<c>LockMode</c>) on real PostgreSQL under JIT.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerPessimisticLockScenarios(PostgresContainer database)
    : PessimisticLockScenarios(database);
