using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Mapping;
using Torpor.Sessions;
using Torpor.Sql.Syntax;
using TUnit.Assertions.Enums;
using static Torpor.Tests.Sessions.SchemaCreation.ScriptedSchema;

namespace Torpor.Tests.Sessions.SchemaCreation.JoinTables;

/// <summary>A join table with a class hierarchy on a side references the hierarchy's table.</summary>
public sealed partial class JoinTableSchemaTests
{
    [Test]
    public async Task AnOwnerInAHierarchyHasOneJoinTableThatReferencesTheRootTable()
    {
        var statements = Of("jt_vehicle_labels", Fleets);

        await Assert.That(statements.Count(IsCreateTable)).IsEqualTo(1);

        await Assert
            .That(statements)
            .Contains(
                """ALTER TABLE "jt_vehicle_labels" ADD CONSTRAINT "jt_vehicle_labels_vehicle_id_fkey" FOREIGN KEY ("vehicle_id") REFERENCES "jt_vehicles" ("id")"""
            );
    }

    [Test]
    public async Task ASubtypeTargetIsReferencedInTheRootTable()
    {
        var statements = Of("jt_fleet_trucks", Fleets);

        await Assert
            .That(statements)
            .Contains(
                """ALTER TABLE "jt_fleet_trucks" ADD CONSTRAINT "jt_fleet_trucks_truck_id_fkey" FOREIGN KEY ("truck_id") REFERENCES "jt_vehicles" ("id")"""
            );
    }

    [Test]
    public async Task ValidationExpectsEachJoinTableOfAHierarchyOnce()
    {
        var database = Database();

        var reader = database.Reader();

        // Every join table is missing; the entity tables of the hierarchy are too, and are left out.
        var missing = Compile(Fleets)
            .CompareSchema(database.Build(), reader)
            .Select(mismatch => mismatch.Table.ToString())
            .Where(table => table is not ("jt_vehicles" or "jt_fleets"))
            .Order(StringComparer.Ordinal)
            .ToList();

        await Assert
            .That(missing)
            .IsEquivalentTo(
                ["jt_fleet_trucks", "jt_links.jt_article_labels", "jt_vehicle_labels"],
                CollectionOrdering.Matching
            );
    }

    private static bool IsCreateTable(string statement) =>
        statement.StartsWith("CREATE TABLE", StringComparison.Ordinal);

    private static void Fleets(MappingCatalog catalog)
    {
        catalog.Add<JtVehiclePersistence, JtVehicle, int, JtVehicleSnapshot>();
        catalog.AddSubclass<JtVehicle, JtTruck>(DiscriminatorFilter.Of("truck"));
        catalog.Add<JtFleetPersistence, JtFleet, int, JtFleetSnapshot>();
        catalog.Add<JtLabelPersistence, JtLabel, int, JtLabelSnapshot>();
        catalog.Add<JtArticlePersistence, JtArticle, int, JtArticleSnapshot>();
    }
}
