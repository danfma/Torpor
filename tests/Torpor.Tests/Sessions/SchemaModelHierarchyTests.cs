using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sql;
using static Torpor.Tests.Sessions.SchemaModelFixtures.DeclaredSchema;

namespace Torpor.Tests.Sessions;

/// <summary>
/// The keys and indexes of associations over a class hierarchy: the one table of the root holds
/// those of every type, and a reference to a subtype is a reference to that table (ADR-0040).
/// </summary>
public class SchemaModelHierarchyTests
{
    [Test]
    public async Task EdgesToASubtypeOrDeclaredOnOneAreKeysOfTheHierarchyTable()
    {
        Declare<Port>(
            "ports",
            associations: Collections(Collection<Port, Tanker>("home_port_id", ownsKey: false))
        );

        Declare<Yard>(
            "yards",
            associations: Collections(Collection<Yard, Tanker>("yard_id", ownsKey: true))
        );

        Declare<Ship>(
            "ships",
            ["id", "home_port_id", "kind", "refit_port_id"],
            discriminator: "kind",
            associations: EntityAssociations.Create(
                [
                    ManyToOneEdge.KeyOnly(typeof(Port), "home_port_id"),
                    ManyToOneEdge.KeyOnly(typeof(Port), "refit_port_id", typeof(Tanker)),
                ],
                [
                    Collection<Tanker, Voyage>("tanker_id", ownsKey: false),
                    Collection<Tanker, Barrel>("tanker_id", ownsKey: true),
                ],
                [Element<Tanker>(TableName.From("tanker_grades"), "tanker_id")]
            )
        );

        Declare<Voyage>(
            "voyages",
            ["id", "tanker_id"],
            associations: EntityAssociations.Create([
                ManyToOneEdge.KeyOnly(typeof(Tanker), "tanker_id"),
            ])
        );

        Declare<Barrel>("barrels", ["id"]);

        var catalog = Compile(
            Register<Port>,
            Register<Yard>,
            Register<Ship>,
            static catalog => catalog.AddSubclass<Ship, Tanker>(DiscriminatorFilter.Of("tanker")),
            Register<Voyage>,
            Register<Barrel>
        );

        await Matches(catalog, "ports", "pk ports_pkey (id)");
        await Matches(catalog, "yards", "pk yards_pkey (id)");

        await Matches(
            catalog,
            "ships",
            "pk ships_pkey (id)",
            "fk ships_yard_id_fkey (yard_id) -> yards (id)",
            "fk ships_home_port_id_fkey (home_port_id) -> ports (id)",
            "fk ships_refit_port_id_fkey (refit_port_id) -> ports (id)",
            "ix ships_home_port_id_idx (home_port_id)",
            "ix ships_yard_id_idx (yard_id)"
        );

        await Matches(
            catalog,
            "voyages",
            "pk voyages_pkey (id)",
            "fk voyages_tanker_id_fkey (tanker_id) -> ships (id)",
            "ix voyages_tanker_id_idx (tanker_id)"
        );

        await Matches(
            catalog,
            "barrels",
            "pk barrels_pkey (id)",
            "fk barrels_tanker_id_fkey (tanker_id) -> ships (id)",
            "ix barrels_tanker_id_idx (tanker_id)"
        );

        await Matches(
            catalog,
            "tanker_grades",
            "fk tanker_grades_tanker_id_fkey (tanker_id) -> ships (id)",
            "ix tanker_grades_tanker_id_idx (tanker_id)"
        );
    }

    private sealed class Port;

    private sealed class Yard;

    private class Ship;

    private sealed class Tanker : Ship;

    private sealed class Voyage;

    private sealed class Barrel;
}
