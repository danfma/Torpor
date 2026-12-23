using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Schema;
using Torpor.Tests.Sessions.SchemaFixtures;
using Torpor.Tests.Sessions.SchemaModelFixtures;
using TUnit.Assertions.Enums;
using static Torpor.Tests.Sessions.SchemaCreation.ScriptedSchema;

namespace Torpor.Tests.Sessions.SchemaCreation;

/// <summary>The table of a class hierarchy in the creation script (ADR-0040, slice 3).</summary>
public class SchemaCreationHierarchyTests
{
    [Test]
    public async Task TheDiscriminatorIsRequiredAndTheColumnsOfSubtypesAreNot()
    {
        Declare<Vehicle>(
            "vehicles",
            [
                Column<Guid>("id"),
                Column<string>("plate"),
                Column<string>("kind", nullable: true),
                Column<int>("axles"),
            ],
            discriminator: "kind"
        );

        var statements = Statements(Register<Vehicle>, Truck);

        await Assert.That(statements.Count).IsEqualTo(1);

        await Assert
            .That(statements[0])
            .IsEqualTo(
                "CREATE TABLE \"vehicles\" (\n    \"id\" uuid NOT NULL,\n    \"plate\" text NOT NULL,\n"
                    + "    \"kind\" text NOT NULL,\n    \"axles\" integer,\n"
                    + "    CONSTRAINT \"vehicles_pkey\" PRIMARY KEY (\"id\")\n)"
            );
    }

    [Test]
    public async Task TheKeyOfACollectionOfASubtypeIsNotRequired()
    {
        Declare<Depot>(
            "depots",
            [Column<Guid>("id")],
            associations: OwnsKey<Depot, Crate>("depot_id")
        );

        Declare<Parcel>(
            "parcels",
            [Column<Guid>("id"), Column<string>("kind")],
            discriminator: "kind"
        );

        var script = Script(Register<Depot>, Register<Parcel>, Boxed).ToString();

        await Assert.That(script).Contains("\"depot_id\" uuid,\n");

        await Assert
            .That(script)
            .Contains("FOREIGN KEY (\"depot_id\") REFERENCES \"depots\" (\"id\")");

        await Assert.That(script).Contains("ON \"parcels\" (\"depot_id\")");
    }

    [Test]
    public async Task AnEntityThatSharesTheTableWithoutTheDiscriminatorIsRefused()
    {
        Declare<Appliance>(
            "appliances",
            [Column<Guid>("id"), Column<string>("kind")],
            discriminator: "kind"
        );

        Declare<ApplianceLabel>("appliances", [Column<Guid>("id")]);

        var refusal = Refusal(Register<Appliance>, Plugged, Register<ApplianceLabel>);

        await Assert
            .That(refusal)
            .Contains(
                $"- Entity '{typeof(ApplianceLabel).FullName}' maps table 'appliances' of a class hierarchy and not its discriminator column 'kind', so it cannot insert a row. Map that column in the entity."
            );
    }

    [Test]
    public async Task AnEntityThatSharesTheTableAndMapsTheDiscriminatorIsScripted()
    {
        Declare<Lamp>("lamps", [Column<Guid>("id"), Column<string>("kind")], discriminator: "kind");

        Declare<LampLabel>("lamps", [Column<Guid>("id"), Column<string>("kind")]);

        var statements = Statements(Register<Lamp>, Dimmed, Register<LampLabel>);

        await Assert.That(statements.Count).IsEqualTo(1);
    }

    [Test]
    public async Task ARequiredColumnThatOnlyTheKeyOfASubtypeCollectionWritesIsRefused()
    {
        Declare<Harbour>(
            "harbours",
            [Column<Guid>("id")],
            associations: OwnsKey<Harbour, Barrel>("harbour_id")
        );

        Declare<Cargo>(
            "cargos",
            [Column<Guid>("id"), Column<string>("kind")],
            discriminator: "kind"
        );

        Declare<CargoSlip>(
            "cargos",
            [Column<Guid>("id"), Column<string>("kind"), Column<Guid>("harbour_id")]
        );

        var refusal = Refusal(Register<Harbour>, Register<Cargo>, Rolled, Register<CargoSlip>);

        await Assert
            .That(refusal)
            .Contains(
                $"- Column 'harbour_id' of table 'cargos' is NOT NULL as '{typeof(CargoSlip).FullName}' maps it, but in the class hierarchy only the 'Barrel' members of Harbour._members write it, so the insert of any other row would fail. Make that member nullable, or give the collection another key column."
            );
    }

    [Test]
    public async Task ValidationReportsARequiredColumnThatOnlyTheKeyOfASubtypeCollectionWrites()
    {
        Declare<Jetty>(
            "jetties",
            [Column<Guid>("id")],
            associations: OwnsKey<Jetty, Keg>("jetty_id")
        );

        Declare<Haul>("hauls", [Column<Guid>("id"), Column<string>("kind")], discriminator: "kind");

        Declare<HaulSlip>(
            "hauls",
            [Column<Guid>("id"), Column<string>("kind"), Column<Guid>("jetty_id")]
        );

        var database = CatalogBuilder.Empty();

        database.Table("public.jetties").Column("id", "uuid");

        database
            .Table("public.hauls")
            .Column("id", "uuid")
            .Column("kind", "text")
            .Column("jetty_id", "uuid");

        var catalog = Compile(Register<Jetty>, Register<Haul>, Poured, Register<HaulSlip>);

        var mismatches = SchemaComparer.Compare(
            catalog.ExpectedTables(),
            catalog.EnumColumns,
            database.Build(),
            database.Reader()
        );

        await Assert
            .That(mismatches.Select(mismatch => (mismatch.Kind, mismatch.Column)))
            .IsEquivalentTo(
                [(SchemaMismatchKind.UnmappedRequiredColumn, (string?)"jetty_id")],
                CollectionOrdering.Matching
            );

        await Assert
            .That(mismatches[0].Message)
            .Contains("in the class hierarchy only the 'Keg' members of Jetty._members write it");
    }

    [Test]
    public async Task AColumnThatOnlyCollectionKeysAddIsNullableWhicheverCollectionComesFirst()
    {
        Declare<Yard>(
            "yards",
            [Column<Guid>("id")],
            associations: DeclaredSchema.Collections(
                DeclaredSchema.Collection<Yard, YardSlip>("yard_id", ownsKey: true),
                DeclaredSchema.Collection<Yard, Bale>("yard_id", ownsKey: true)
            )
        );

        Declare<Stock>(
            "stocks",
            [Column<Guid>("id"), Column<string>("kind")],
            discriminator: "kind"
        );

        Declare<YardSlip>("stocks", [Column<Guid>("id"), Column<string>("kind")]);

        Declare<Dock>(
            "docks",
            [Column<Guid>("id")],
            associations: DeclaredSchema.Collections(
                DeclaredSchema.Collection<Dock, Crock>("dock_id", ownsKey: true),
                DeclaredSchema.Collection<Dock, DockSlip>("dock_id", ownsKey: true)
            )
        );

        Declare<Ware>("wares", [Column<Guid>("id"), Column<string>("kind")], discriminator: "kind");

        Declare<DockSlip>("wares", [Column<Guid>("id"), Column<string>("kind")]);

        var flatFirst = Script(Register<Yard>, Register<Stock>, Baled, Register<YardSlip>);
        var subtypeFirst = Script(Register<Dock>, Register<Ware>, Fired, Register<DockSlip>);

        await Assert.That(flatFirst.ToString()).Contains("\"yard_id\" uuid,\n");
        await Assert.That(subtypeFirst.ToString()).Contains("\"dock_id\" uuid,\n");
    }

    [Test]
    public async Task ANullableColumnThatTheKeyOfASubtypeCollectionWritesIsScripted()
    {
        Declare<Quay>("quays", [Column<Guid>("id")], associations: OwnsKey<Quay, Drum>("quay_id"));

        Declare<Freight>(
            "freights",
            [Column<Guid>("id"), Column<string>("kind")],
            discriminator: "kind"
        );

        Declare<FreightSlip>(
            "freights",
            [Column<Guid>("id"), Column<string>("kind"), Column<Guid>("quay_id", nullable: true)]
        );

        var script = Script(Register<Quay>, Register<Freight>, Tapped, Register<FreightSlip>);

        await Assert.That(script.ToString()).Contains("\"quay_id\" uuid,\n");
    }

    [Test]
    public async Task AKeyLeafThatTheHierarchyWritesItselfStaysRequired()
    {
        Declare<Wharf>(
            "wharves",
            [Column<Guid>("region"), Column<Guid>("id")],
            key: ["region", "id"],
            associations: DeclaredSchema.Collections(
                DeclaredSchema.Collection<Wharf, Sack>(
                    KeyColumns.Of("region", "wharf_id"),
                    ownsKey: true
                )
            )
        );

        Declare<Goods>(
            "goods",
            [Column<Guid>("region"), Column<Guid>("id"), Column<string>("kind")],
            key: ["region", "id"],
            discriminator: "kind"
        );

        var catalog = Compile(Register<Wharf>, Register<Goods>, Sewn);
        var script = catalog.CreationScript(PostgreSqlDialect.Instance).ToString();

        await Assert
            .That(script)
            .Contains("CREATE TABLE \"goods\" (\n    \"region\" uuid NOT NULL,\n");

        await Assert
            .That(
                catalog
                    .ExpectedTables()
                    .Single(table => table.Table.Name == "goods")
                    .Columns.Where(column => column.OnlyWriter is not null)
                    .Select(column => column.Name)
            )
            .IsEquivalentTo(["wharf_id"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task TwoHierarchiesOfOneTableWithDifferentDiscriminatorsAreRefused()
    {
        Declare<Piano>(
            "instruments",
            [Column<Guid>("id"), Column<string>("family")],
            discriminator: "family"
        );

        Declare<Violin>(
            "instruments",
            [Column<Guid>("id"), Column<string>("shape")],
            discriminator: "shape"
        );

        var refusal = Refusal(Register<Piano>, Register<Violin>);

        await Assert
            .That(refusal)
            .Contains(
                $"'{typeof(Piano).FullName}' maps table 'instruments' of a class hierarchy and not its discriminator column 'shape'"
            );

        await Assert
            .That(refusal)
            .Contains(
                $"'{typeof(Violin).FullName}' maps table 'instruments' of a class hierarchy and not its discriminator column 'family'"
            );
    }

    [Test]
    public async Task TwoHierarchiesOfOneTableWithOneDiscriminatorAreScripted()
    {
        Declare<Oboe>("winds", [Column<Guid>("id"), Column<string>("kind")], discriminator: "kind");

        Declare<Flute>(
            "winds",
            [Column<Guid>("id"), Column<string>("kind")],
            discriminator: "kind"
        );

        var statements = Statements(Register<Oboe>, Register<Flute>);

        await Assert.That(statements.Count).IsEqualTo(1);
    }

    private static void Rolled(MappingCatalog catalog) =>
        catalog.AddSubclass<Cargo, Barrel>(DiscriminatorFilter.Of("barrel"));

    private static void Baled(MappingCatalog catalog) =>
        catalog.AddSubclass<Stock, Bale>(DiscriminatorFilter.Of("bale"));

    private static void Fired(MappingCatalog catalog) =>
        catalog.AddSubclass<Ware, Crock>(DiscriminatorFilter.Of("crock"));

    private static void Poured(MappingCatalog catalog) =>
        catalog.AddSubclass<Haul, Keg>(DiscriminatorFilter.Of("keg"));

    private static void Tapped(MappingCatalog catalog) =>
        catalog.AddSubclass<Freight, Drum>(DiscriminatorFilter.Of("drum"));

    private static void Sewn(MappingCatalog catalog) =>
        catalog.AddSubclass<Goods, Sack>(DiscriminatorFilter.Of("sack"));

    private static void Dimmed(MappingCatalog catalog) =>
        catalog.AddSubclass<Lamp, Dimmer>(DiscriminatorFilter.Of("dimmer"));

    private static void Plugged(MappingCatalog catalog) =>
        catalog.AddSubclass<Appliance, Kettle>(DiscriminatorFilter.Of("kettle"));

    private static void Truck(MappingCatalog catalog) =>
        catalog.AddSubclass<Vehicle, Lorry>(DiscriminatorFilter.Of("lorry"));

    private static void Boxed(MappingCatalog catalog) =>
        catalog.AddSubclass<Parcel, Crate>(DiscriminatorFilter.Of("crate"));

    private class Vehicle;

    private sealed class Lorry : Vehicle;

    private class Parcel;

    private sealed class Crate : Parcel;

    private sealed class Depot;

    private class Appliance;

    private sealed class Kettle : Appliance;

    private sealed class ApplianceLabel;

    private class Lamp;

    private sealed class Dimmer : Lamp;

    private sealed class LampLabel;

    private sealed class Harbour;

    private class Cargo;

    private sealed class Barrel : Cargo;

    private sealed class CargoSlip;

    private sealed class Yard;

    private class Stock;

    private sealed class Bale : Stock;

    private sealed class YardSlip;

    private sealed class Dock;

    private class Ware;

    private sealed class Crock : Ware;

    private sealed class DockSlip;

    private sealed class Jetty;

    private class Haul;

    private sealed class Keg : Haul;

    private sealed class HaulSlip;

    private sealed class Quay;

    private class Freight;

    private sealed class Drum : Freight;

    private sealed class FreightSlip;

    private sealed class Wharf;

    private class Goods;

    private sealed class Sack : Goods;

    private sealed class Piano;

    private sealed class Violin;

    private sealed class Oboe;

    private sealed class Flute;
}
