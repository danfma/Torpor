using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sql;
using static Torpor.Tests.Sessions.SchemaModelFixtures.DeclaredSchema;

namespace Torpor.Tests.Sessions;

/// <summary>
/// The keys, foreign keys and indexes of the expected tables of entities (ADR-0040, Decision 4) and
/// their names (Decision 5), over hand-declared mappings. Each test names its own entity types.
/// </summary>
public sealed class SchemaModelTests
{
    [Test]
    public async Task AGlobalTargetIsReferencedWithoutATenantAndATenantTargetWithIt()
    {
        Declare<Currency>("currencies");
        Declare<Team>("teams", ["id", "tenant_id"], tenant: "tenant_id");

        Declare<Account>(
            "accounts",
            ["id", "org_id", "currency_id", "team_id"],
            tenant: "org_id",
            associations: EntityAssociations.Create([
                ManyToOneEdge.KeyOnly(typeof(Currency), "currency_id"),
                ManyToOneEdge.KeyOnly(typeof(Team), "team_id"),
            ])
        );

        var catalog = Compile(Register<Currency>, Register<Team>, Register<Account>);

        await Matches(catalog, "currencies", "pk currencies_pkey (id)");

        await Matches(
            catalog,
            "accounts",
            "pk accounts_pkey (org_id, id)",
            "fk accounts_currency_id_fkey (currency_id) -> currencies (id)",
            "fk accounts_org_id_team_id_fkey (org_id, team_id) -> teams (tenant_id, id)"
        );
    }

    [Test]
    public async Task ACompositeKeyIsThePrimaryKeyAndTheTargetOfACompositeForeignKey()
    {
        Declare<Bin>("bins", ["warehouse_id", "code"], ["warehouse_id", "code"]);

        Declare<Pick>(
            "picks",
            ["id", "bin_warehouse", "bin_code"],
            associations: EntityAssociations.Create([
                ManyToOneEdge.KeyOnly(typeof(Bin), KeyColumns.Of("bin_warehouse", "bin_code")),
            ])
        );

        var catalog = Compile(Register<Bin>, Register<Pick>);

        await Matches(catalog, "bins", "pk bins_pkey (warehouse_id, code)");

        await Matches(
            catalog,
            "picks",
            "pk picks_pkey (id)",
            "fk picks_bin_warehouse_bin_code_fkey (bin_warehouse, bin_code) -> bins (warehouse_id, code)"
        );
    }

    [Test]
    public async Task ASharedTableHasOneKeyAndEachIdenticalForeignKeyAndIndexOnce()
    {
        Declare<Country>(
            "countries",
            associations: Collections(
                Collection<Country, Reader>("country_id", ownsKey: false),
                Collection<Country, Writer>("country_id", ownsKey: false)
            )
        );

        Declare<Reader>(
            "people",
            ["id", "country_id"],
            associations: References<Country>("country_id")
        );

        Declare<Writer>(
            "people",
            ["id", "country_id"],
            associations: References<Country>("country_id")
        );

        var catalog = Compile(Register<Country>, Register<Reader>, Register<Writer>);

        await Matches(
            catalog,
            "people",
            "pk people_pkey (id)",
            "fk people_country_id_fkey (country_id) -> countries (id)",
            "ix people_country_id_idx (country_id)"
        );
    }

    [Test]
    public async Task TheKeyOfASharedTableIsThatOfTheFirstEntityByNameNotByRegistration()
    {
        Declare<Alpha>("shared", ["id", "code"], ["id"]);
        Declare<Beta>("shared", ["id", "code"], ["code"]);

        // Beta takes its slot first, so the catalog lists it first.
        var catalog = Compile(Register<Beta>, Register<Alpha>);

        await Matches(catalog, "shared", "pk shared_pkey (id)");
    }

    [Test]
    public async Task AnIndexThatThePrimaryKeyStartsWithIsSkipped()
    {
        Declare<Order>(
            "orders",
            ["id", "tenant_id"],
            tenant: "tenant_id",
            associations: Collections(Collection<Order, Line>("order_id", ownsKey: false))
        );

        Declare<Line>(
            "lines",
            ["order_id", "number", "tenant_id"],
            ["order_id", "number"],
            tenant: "tenant_id",
            associations: References<Order>("order_id")
        );

        var catalog = Compile(Register<Order>, Register<Line>);

        await Matches(
            catalog,
            "lines",
            "pk lines_pkey (tenant_id, order_id, number)",
            "fk lines_tenant_id_order_id_fkey (tenant_id, order_id) -> orders (tenant_id, id)"
        );
    }

    [Test]
    public async Task AnIndexWhoseColumnsThePrimaryKeyHoldsInAnotherOrderIsKept()
    {
        Declare<Parade>(
            "parades",
            associations: Collections(Collection<Parade, Float>("parade_id", ownsKey: false))
        );

        Declare<Float>(
            "floats",
            ["number", "parade_id"],
            ["number", "parade_id"],
            associations: References<Parade>("parade_id")
        );

        var catalog = Compile(Register<Parade>, Register<Float>);

        await Matches(
            catalog,
            "floats",
            "pk floats_pkey (number, parade_id)",
            "fk floats_parade_id_fkey (parade_id) -> parades (id)",
            "ix floats_parade_id_idx (parade_id)"
        );
    }

    [Test]
    public async Task ConstraintNamesLeaveOutTheSchemaOfTheirTable()
    {
        Declare<Ledger>(
            "ledgers",
            schema: "sales",
            associations: EntityAssociations.Create(
                [],
                [Collection<Ledger, Entry>("ledger_id", ownsKey: false)],
                [Element<Ledger>(TableName.From("sales", "ledger_tags"), "ledger_id")]
            )
        );

        Declare<Entry>(
            "entries",
            ["id", "ledger_id"],
            schema: "sales",
            associations: References<Ledger>("ledger_id")
        );

        var catalog = Compile(Register<Ledger>, Register<Entry>);

        await Matches(catalog, "ledgers", "pk ledgers_pkey (id)");

        await Matches(
            catalog,
            "entries",
            "pk entries_pkey (id)",
            "fk entries_ledger_id_fkey (ledger_id) -> sales.ledgers (id)",
            "ix entries_ledger_id_idx (ledger_id)"
        );

        await Matches(
            catalog,
            "ledger_tags",
            "fk ledger_tags_ledger_id_fkey (ledger_id) -> sales.ledgers (id)",
            "ix ledger_tags_ledger_id_idx (ledger_id)"
        );
    }

    [Test]
    public async Task AHierarchyRootHasItsKeysAndIndexesAndItsSubclassesAddNothing()
    {
        Declare<Garage>(
            "garages",
            associations: Collections(Collection<Garage, Vehicle>("garage_id", ownsKey: false))
        );

        Declare<Vehicle>(
            "vehicles",
            ["id", "garage_id", "kind"],
            discriminator: "kind",
            associations: EntityAssociations.Create(
                [ManyToOneEdge.KeyOnly(typeof(Garage), "garage_id")],
                [],
                [Element<Vehicle>(TableName.From("vehicle_tags"), "vehicle_id")]
            )
        );

        // The subclasses register first, so they take the earlier slots.
        var catalog = Compile(
            catalog => catalog.AddSubclass<Vehicle, Truck>(DiscriminatorFilter.Of("truck")),
            catalog => catalog.AddSubclass<Vehicle, Van>(DiscriminatorFilter.Of("van")),
            Register<Garage>,
            Register<Vehicle>
        );

        await Matches(
            catalog,
            "vehicles",
            "pk vehicles_pkey (id)",
            "fk vehicles_garage_id_fkey (garage_id) -> garages (id)",
            "ix vehicles_garage_id_idx (garage_id)"
        );

        await Matches(
            catalog,
            "vehicle_tags",
            "fk vehicle_tags_vehicle_id_fkey (vehicle_id) -> vehicles (id)",
            "ix vehicle_tags_vehicle_id_idx (vehicle_id)"
        );

        var tables = catalog.ExpectedTables();

        await Assert.That(tables.Count).IsEqualTo(3);

        await Assert
            .That(tables.Single(table => table.Table.Name == "vehicles").Entity)
            .IsEqualTo(typeof(Vehicle).FullName);
    }

    private sealed class Currency;

    private sealed class Account;

    private sealed class Bin;

    private sealed class Pick;

    private sealed class Team;

    private sealed class Country;

    private sealed class Reader;

    private sealed class Writer;

    private sealed class Alpha;

    private sealed class Beta;

    private sealed class Order;

    private sealed class Line;

    private sealed class Parade;

    private sealed class Float;

    private sealed class Ledger;

    private sealed class Entry;

    private sealed class Garage;

    private class Vehicle;

    private sealed class Truck : Vehicle;

    private sealed class Van : Vehicle;
}
