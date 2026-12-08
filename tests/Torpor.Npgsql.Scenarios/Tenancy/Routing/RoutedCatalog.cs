using System;
using Torpor.Npgsql.Scenarios.Topics;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql.Providers;
using Torpor.Testing.Publishing.Tenancy;

namespace Torpor.Npgsql.Scenarios.Tenancy.Routing;

/// <summary>
/// The mappings every route shares: the tenant-owned folders and documents (routed and
/// column-isolated) and the global <c>topics</c> (isolated by the route alone).
/// </summary>
internal static class RoutedCatalog
{
    public static void AddTo(MappingCatalog catalog)
    {
        catalog.Add<TopicPersistence, Topic, string, TopicSnapshot>();
        catalog.Add<TenantFolderPersistence, TenantFolder, Guid, TenantFolderSnapshot>();
        catalog.Add<TenantDocumentPersistence, TenantDocument, Guid, TenantDocumentSnapshot>();
    }

    /// <summary>A factory compiled once against <paramref name="template"/> and routed per tenant.</summary>
    public static SessionFactory Factory(DatabaseProvider template, params TenantRoute[] routes) =>
        SessionFactory.Create(
            template,
            AddTo,
            TenantIsolation.Database(
                TenantRoutes.From(
                    Array.ConvertAll(routes, route =>
                        System.Collections.Generic.KeyValuePair.Create(route.Tenant, route.Provider)
                    )
                )
            )
        );
}
