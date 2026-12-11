using Torpor.Npgsql.Scenarios.Documents;

namespace Torpor.Npgsql.AotTests;

/// <summary>The identical jsonb document scenarios as a native executable.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentDocumentScenarios(EnvironmentDatabase database)
    : DocumentScenarios(database);
