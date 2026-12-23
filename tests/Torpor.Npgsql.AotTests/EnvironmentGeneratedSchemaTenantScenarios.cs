using Torpor.Npgsql.Scenarios.Tenancy;

namespace Torpor.Npgsql.AotTests;

/// <summary>The scenarios of <see cref="TenantScenarios"/> on the generated schema, as a native executable.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<ScriptedEnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentGeneratedSchemaTenantScenarios(ScriptedEnvironmentDatabase database)
    : TenantScenarios(database);
