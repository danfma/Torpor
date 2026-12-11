using Torpor.Npgsql.Scenarios.Observability;

namespace Torpor.Npgsql.AotTests;

/// <summary>The identical statement observability scenarios as a native executable (ADR-0028).</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentStatementObservabilityScenarios(EnvironmentDatabase database)
    : StatementObservabilityScenarios(database);
