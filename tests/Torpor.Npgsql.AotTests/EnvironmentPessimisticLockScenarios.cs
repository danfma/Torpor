using Torpor.Npgsql.Scenarios.Locking;

namespace Torpor.Npgsql.AotTests;

/// <summary>The identical pessimistic locking scenarios as a native executable.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentPessimisticLockScenarios(EnvironmentDatabase database)
    : PessimisticLockScenarios(database);
