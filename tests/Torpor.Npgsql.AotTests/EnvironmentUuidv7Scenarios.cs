using Torpor.Npgsql.Scenarios.Identifiers;

namespace Torpor.Npgsql.AotTests;

/// <summary>Runs every scenario of <see cref="Uuidv7Scenarios"/> as Native AOT against <c>TORPOR_TEST_PG</c>.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentUuidv7Scenarios(EnvironmentDatabase database)
    : Uuidv7Scenarios(database);
