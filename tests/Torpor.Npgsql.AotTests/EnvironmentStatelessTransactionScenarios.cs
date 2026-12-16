using Torpor.Npgsql.Scenarios.Stateless;

namespace Torpor.Npgsql.AotTests;

/// <summary>The identical stateless transaction scenarios as a native executable.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentStatelessTransactionScenarios(EnvironmentDatabase database)
    : StatelessTransactionScenarios(database);
