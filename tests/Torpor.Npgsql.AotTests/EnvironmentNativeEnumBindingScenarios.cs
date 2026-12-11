using Torpor.Npgsql.Scenarios.Enums;

namespace Torpor.Npgsql.AotTests;

/// <summary>The identical native enum binding scenarios as a native executable.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentNativeEnumBindingScenarios(EnvironmentDatabase database)
    : NativeEnumBindingScenarios(database);
