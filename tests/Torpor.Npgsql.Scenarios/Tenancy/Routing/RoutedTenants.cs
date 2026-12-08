using System;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.MultiTenancy;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.Diagnostics;
using Torpor.Sessions;
using Torpor.Sql.Providers;

namespace Torpor.Npgsql.Scenarios.Tenancy.Routing;

/// <summary>
/// Two tenants on physical routes of one kind, seeded with the same identifiers, behind one
/// factory whose template is a logged pool on the scenario database's public schema.
/// </summary>
internal sealed class RoutedTenants : IAsyncDisposable
{
    /// <summary>The key every route and the template's public schema hold a different topic under.</summary>
    public const string SharedTopic = "shared";

    private readonly NpgsqlDataSource _templatePool;
    private readonly CommandLog _templateLog;

    private RoutedTenants(
        TenantRoute a,
        TenantRoute b,
        NpgsqlDataSource templatePool,
        CommandLog templateLog
    )
    {
        A = a;
        B = b;
        _templatePool = templatePool;
        _templateLog = templateLog;
        Template = NpgsqlProvider.Create(templatePool);
    }

    public TenantRoute A { get; }

    public TenantRoute B { get; }

    /// <summary>Gets the compilation template, also the provider of explicit global sessions.</summary>
    public DatabaseProvider Template { get; }

    /// <summary>Gets the statements the template's pool sent.</summary>
    public string TemplateStatements => _templateLog.Statements;

    /// <summary>Gets the identifier both routes hold a folder under.</summary>
    public Guid Folder { get; } = Guid.NewGuid();

    /// <summary>Gets the identifier both routes hold a document of that folder under.</summary>
    public Guid Document { get; } = Guid.NewGuid();

    /// <summary>Gets each route with the label its seeded rows carry.</summary>
    public (TenantRoute Route, string Label)[] Routes => [(A, "A"), (B, "B")];

    /// <summary>One factory over both routes, compiled once against the template.</summary>
    public SessionFactory Factory() => RoutedCatalog.Factory(Template, A, B);

    public async ValueTask DisposeAsync()
    {
        await _templatePool.DisposeAsync();
        await A.DisposeAsync();
        await B.DisposeAsync();
    }

    public static async Task<RoutedTenants> CreateAsync(ScenarioDatabase database, RouteKind kind)
    {
        var log = new CommandLog();

        var templatePool = new NpgsqlSlimDataSourceBuilder(database.ConnectionString)
            .UseLoggerFactory(log)
            .Build();

        var tenants = new RoutedTenants(
            await RouteAsync(database, kind, "plain"),
            await RouteAsync(database, kind, "Quoted \"B\", public.x; --"),
            templatePool,
            log
        );

        foreach (var (route, label) in tenants.Routes)
        {
            await route.SeedTopicAsync(SharedTopic, label);
            await route.SeedFolderAsync(tenants.Folder, route.Tenant.Value, label);

            await route.SeedDocumentAsync(
                tenants.Document,
                route.Tenant.Value,
                $"{label} child",
                tenants.Folder
            );
        }

        return tenants;
    }

    /// <summary>
    /// A database of its own, or a schema whose name carries <paramref name="flavour"/>: quotes,
    /// a comma, a dot and SQL-shaped text must stay one identifier on the server too.
    /// </summary>
    private static Task<TenantRoute> RouteAsync(
        ScenarioDatabase database,
        RouteKind kind,
        string flavour
    ) =>
        kind == RouteKind.Database
            ? TenantRoute.InDatabaseAsync(database)
            : TenantRoute.InSchemaAsync(
                database,
                PostgreSqlSchemaName.From($"{flavour} {Guid.NewGuid():N}")
            );
}
