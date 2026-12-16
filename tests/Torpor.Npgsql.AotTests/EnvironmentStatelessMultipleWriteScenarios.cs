using Torpor.Npgsql.Scenarios.Stateless;

namespace Torpor.Npgsql.AotTests;

/// <summary>The identical stateless multiple-write scenarios as a native executable.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentStatelessMultipleWriteScenarios(EnvironmentDatabase database)
    : StatelessMultipleWriteScenarios(database);
