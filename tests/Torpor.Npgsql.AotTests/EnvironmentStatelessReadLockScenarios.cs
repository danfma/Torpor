using Torpor.Npgsql.Scenarios.Stateless;

namespace Torpor.Npgsql.AotTests;

/// <summary>The identical stateless read-lock scenarios as a native executable.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentStatelessReadLockScenarios(EnvironmentDatabase database)
    : StatelessReadLockScenarios(database);
