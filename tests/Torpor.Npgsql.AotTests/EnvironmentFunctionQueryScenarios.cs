using Torpor.Npgsql.Scenarios.Contexts;

namespace Torpor.Npgsql.AotTests;

/// <summary>The identical query function scenarios as a native executable.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentFunctionQueryScenarios(EnvironmentDatabase database)
    : FunctionQueryScenarios(database);
