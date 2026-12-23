using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Mapping;
using Torpor.Sessions;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions.SchemaCreation.JoinTables;

// The second index of a tenant's join table to a global target has the columns of the foreign key to
// that target, so it has no tenant column (ADR-0040, Decision 4).
public sealed partial class JoinTableSchemaTests
{
    [Test]
    [Arguments(
        "jt_regional_distribution_organization_certification_labels",
        "jt_regional_distribution_organization_certificatio_1dcd6dd1_idx",
        "\"certification_label_id\""
    )]
    [Arguments("jt_depot_archive", "jt_depot_archive_branch_isbn_idx", "\"branch\", \"isbn\"")]
    [Arguments("jt_depot_stock", "jt_depot_stock_branch_isbn_idx", "\"branch\", \"isbn\"")]
    public async Task ATenantJoinTableIndexesAGlobalTargetByItsKeyAlone(
        string table,
        string index,
        string columns
    )
    {
        var indexes = Of(table, TenantsOfGlobalTargets)
            .Where(statement => statement.StartsWith("CREATE INDEX", StringComparison.Ordinal));

        await Assert
            .That(indexes)
            .IsEquivalentTo(
                [$"CREATE INDEX \"{index}\" ON \"{table}\" ({columns})"],
                CollectionOrdering.Matching
            );
    }

    private static void TenantsOfGlobalTargets(MappingCatalog catalog)
    {
        Organizations(catalog);
        Shelves(catalog);
        catalog.Add<JtDepotPersistence, JtDepot, JtShelfKey, JtDepotSnapshot>();
    }
}
