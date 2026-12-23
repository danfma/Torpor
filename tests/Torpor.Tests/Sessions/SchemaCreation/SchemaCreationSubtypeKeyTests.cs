using System;
using System.Collections.Generic;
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

/// <summary>
/// The key of a collection of a subtype, which only some rows of the hierarchy's table write
/// (ADR-0040, Decision 6).
/// </summary>
public class SchemaCreationSubtypeKeyTests
{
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
                $"- Column 'harbour_id' of table 'cargos' is NOT NULL as '{typeof(CargoSlip).FullName}' maps it, and in the class hierarchy the 'Barrel' members of Harbour._members write it but not every insert does, so an insert that leaves it out would fail. Make that member nullable."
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

        var mismatches = Mismatches(catalog, database);

        await Assert
            .That(mismatches.Select(mismatch => (mismatch.Kind, mismatch.Column)))
            .IsEquivalentTo(
                [(SchemaMismatchKind.UnmappedRequiredColumn, (string?)"jetty_id")],
                CollectionOrdering.Matching
            );

        await Assert
            .That(mismatches[0].Message)
            .EndsWith(
                $"is NOT NULL without a default, and in the class hierarchy the 'Keg' members of Jetty._members write it but not every insert does, so an insert that leaves it out fails. '{typeof(HaulSlip).FullName}' maps it with a member that cannot hold null: make that member and the column nullable, or give the column a default."
            );
    }

    [Test]
    public async Task ValidationAsksForANullableColumnThatOnlyTheCollectionKeyAdds()
    {
        Declare<Berth>(
            "berths",
            [Column<Guid>("id")],
            associations: OwnsKey<Berth, Cask>("berth_id")
        );

        Declare<Tow>("tows", [Column<Guid>("id"), Column<string>("kind")], discriminator: "kind");

        var database = CatalogBuilder.Empty();

        database.Table("public.berths").Column("id", "uuid");

        database
            .Table("public.tows")
            .Column("id", "uuid")
            .Column("kind", "text")
            .Column("berth_id", "uuid");

        var mismatches = Mismatches(Compile(Register<Berth>, Register<Tow>, Stored), database);

        await Assert
            .That(mismatches.Select(mismatch => (mismatch.Kind, mismatch.Column)))
            .IsEquivalentTo(
                [(SchemaMismatchKind.UnmappedRequiredColumn, (string?)"berth_id")],
                CollectionOrdering.Matching
            );

        await Assert
            .That(mismatches[0].Message)
            .EndsWith(
                "is NOT NULL without a default, and in the class hierarchy the 'Cask' members of Berth._members write it but not every insert does, so it must be nullable or have a default."
            );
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
    public async Task ValidationReportsAColumnMappedAsNullableOnce()
    {
        Declare<Pier>("piers", [Column<Guid>("id")], associations: OwnsKey<Pier, Tun>("pier_id"));

        Declare<Load>("loads", [Column<Guid>("id"), Column<string>("kind")], discriminator: "kind");

        Declare<LoadSlip>(
            "loads",
            [Column<Guid>("id"), Column<string>("kind"), Column<Guid>("pier_id", nullable: true)]
        );

        var database = CatalogBuilder.Empty();

        database.Table("public.piers").Column("id", "uuid");

        database
            .Table("public.loads")
            .Column("id", "uuid")
            .Column("kind", "text")
            .Column("pier_id", "uuid");

        var mismatches = Mismatches(
            Compile(Register<Pier>, Register<Load>, Filled, Register<LoadSlip>),
            database
        );

        await Assert
            .That(mismatches.Select(mismatch => mismatch.Kind))
            .IsEquivalentTo([SchemaMismatchKind.ColumnRejectsNull], CollectionOrdering.Matching);

        await Assert
            .That(mismatches[0].Message)
            .EndsWith(
                $"is NOT NULL, but its member can hold null: writing null fails. '{typeof(LoadSlip).FullName}' maps it, and in the class hierarchy the 'Tun' members of Pier._members write it but not every insert does, so making that member required alone does not fix it. Make the column nullable, or make the member required and give the column a default."
            );
    }

    [Test]
    public async Task ValidationAcceptsARequiredColumnThatHasADefault()
    {
        Declare<Mole>("moles", [Column<Guid>("id")], associations: OwnsKey<Mole, Vat>("mole_id"));

        Declare<Stack>(
            "stacks",
            [Column<Guid>("id"), Column<string>("kind")],
            discriminator: "kind"
        );

        Declare<StackSlip>(
            "stacks",
            [Column<Guid>("id"), Column<string>("kind"), Column<Guid>("mole_id")]
        );

        var database = CatalogBuilder.Empty();

        database.Table("public.moles").Column("id", "uuid");

        database
            .Table("public.stacks")
            .Column("id", "uuid")
            .Column("kind", "text")
            .Column("mole_id", "uuid", hasDefault: true);

        var mismatches = Mismatches(
            Compile(Register<Mole>, Register<Stack>, Piled, Register<StackSlip>),
            database
        );

        await Assert.That(mismatches).IsEmpty();
    }

    private static void Rolled(MappingCatalog catalog) =>
        catalog.AddSubclass<Cargo, Barrel>(DiscriminatorFilter.Of("barrel"));

    private static void Baled(MappingCatalog catalog) =>
        catalog.AddSubclass<Stock, Bale>(DiscriminatorFilter.Of("bale"));

    private static void Fired(MappingCatalog catalog) =>
        catalog.AddSubclass<Ware, Crock>(DiscriminatorFilter.Of("crock"));

    private static void Poured(MappingCatalog catalog) =>
        catalog.AddSubclass<Haul, Keg>(DiscriminatorFilter.Of("keg"));

    private static void Stored(MappingCatalog catalog) =>
        catalog.AddSubclass<Tow, Cask>(DiscriminatorFilter.Of("cask"));

    private static void Tapped(MappingCatalog catalog) =>
        catalog.AddSubclass<Freight, Drum>(DiscriminatorFilter.Of("drum"));

    private static void Sewn(MappingCatalog catalog) =>
        catalog.AddSubclass<Goods, Sack>(DiscriminatorFilter.Of("sack"));

    private static IReadOnlyList<SchemaMismatch> Mismatches(
        CompiledCatalog catalog,
        CatalogBuilder database
    ) =>
        SchemaComparer.Compare(
            catalog.ExpectedTables(),
            catalog.EnumColumns,
            database.Build(),
            database.Reader()
        );

    private static void Filled(MappingCatalog catalog) =>
        catalog.AddSubclass<Load, Tun>(DiscriminatorFilter.Of("tun"));

    private static void Piled(MappingCatalog catalog) =>
        catalog.AddSubclass<Stack, Vat>(DiscriminatorFilter.Of("vat"));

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

    private sealed class Berth;

    private class Tow;

    private sealed class Cask : Tow;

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

    private sealed class Pier;

    private class Load;

    private sealed class Tun : Load;

    private sealed class LoadSlip;

    private sealed class Mole;

    private class Stack;

    private sealed class Vat : Stack;

    private sealed class StackSlip;
}
