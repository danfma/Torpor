using Torpor.Npgsql.Scenarios.Tenancy.Routing;

namespace Torpor.Npgsql.AotTests;

/// <summary>The identical schema route lifecycle scenarios as a native executable.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentSchemaRouteScenarios(EnvironmentDatabase database)
    : SchemaRouteScenarios(database);
