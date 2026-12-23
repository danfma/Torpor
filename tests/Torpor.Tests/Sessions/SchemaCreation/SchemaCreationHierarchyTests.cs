using System;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sql;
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

    private sealed class Piano;

    private sealed class Violin;

    private sealed class Oboe;

    private sealed class Flute;
}
