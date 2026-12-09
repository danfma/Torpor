using Torpor.Npgsql.Scenarios.Contexts;

namespace Torpor.Npgsql.AotTests;

/// <summary>The identical session context scenarios as a native executable.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentContextScenarios(EnvironmentDatabase database)
    : ContextScenarios(database);
