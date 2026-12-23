using System;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Enums;
using Torpor.Sql.Schema;
using Torpor.Tests.Sessions.Inheritance;
using Torpor.Tests.Sessions.SchemaModelFixtures;
using Torpor.Tests.Sql.Syntax;
using static Torpor.Tests.Sessions.SchemaCreation.ScriptedSchema;

namespace Torpor.Tests.Sessions.SchemaCreation;

/// <summary>
/// One test per message of ADR-0040, Decision 6, over hand-declared mappings. Each test names its
/// own entity types, whose full names the messages carry.
/// </summary>
public sealed class SchemaCreationRefusalTests
{
    private const string One = "The schema creation script cannot be written (1 problem):\n- ";

    [Test]
    public async Task ADialectWithoutTheCapabilityIsRefusedFirstAndAlone()
    {
        Declare<Lone>("lones", [Column<uint>("id")]);

        await Assert
            .That(Refusal(Compile(Register<Lone>), new DelegatingDialect()))
            .IsEqualTo("The dialect 'DelegatingDialect' cannot write a schema creation script.");
    }

    [Test]
    public async Task AProviderTypeWithoutADefault()
    {
        Declare<Counter>("counters", [Column<Guid>("id"), Column<uint>("hits")]);

        await Assert
            .That(Refusal(Register<Counter>))
            .IsEqualTo(
                $"{One}Column 'hits' of table 'counters' ('{Name<Counter>()}') stores 'System.UInt32', which has no default database type."
            );
    }

    [Test]
    [Arguments("mood")]
    [Arguments("extensions.citext")]
    // Both cases declare the columns of one entity type, which is static.
    [NotInParallel]
    public async Task ADatabaseTypeTheScriptDoesNotCreate(string type)
    {
        Declare<Note>("notes", [Column<Guid>("id"), Column<string>("body", type: type)]);

        await Assert
            .That(Refusal(Register<Note>))
            .IsEqualTo(
                $"{One}Column 'body' of table 'notes' has the database type '{type}'. The script creates only the types that the mappings register, and one other type refuses the whole script: generate it from a factory without the mapping that declares '{Name<Note>()}' and the mappings that reference it, and write their tables by hand."
            );
    }

    [Test]
    public async Task AJsonbColumnAndARegisteredEnumColumnAreScripted()
    {
        Declare<Leaflet>(
            "leaflets",
            [
                Column<Guid>("id"),
                Column<string>("body", type: "jsonb"),
                Column<string>("mood", type: "mood"),
            ]
        );

        var message = Refusal(Register<Leaflet>, catalog =>
            catalog.AddEnumColumn(NativeEnumColumn.Of(null, "leaflets", "mood", "mood", "calm"))
        );

        await Assert.That(message).IsEqualTo("no refusal");
    }

    [Test]
    public async Task AnEntityWithoutColumnDefinitions()
    {
        Declare<Bare>("bares", [Column<Guid>("id"), Column<string>("name")]);
        Declared<Bare>.Definitions = [];

        await Assert
            .That(Refusal(Register<Bare>))
            .IsEqualTo(
                $"{One}Entity '{Name<Bare>()}' has no column definitions, so the column types of table 'bares' are unknown."
            );
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ASharedColumnOfAnotherTypeOrNullability(bool nullability)
    {
        Declare<Left>("pairs", [Column<Guid>("id"), Column<string>("value")]);

        Declare<Right>(
            "pairs",
            [
                Column<Guid>("id"),
                nullability ? Column<string>("value", nullable: true) : Column<int>("value"),
            ]
        );

        // Right is registered first: the message still names the entities in ordinal order.
        await Assert
            .That(Refusal(Register<Right>, Register<Left>))
            .IsEqualTo(
                $"{One}Entities '{Name<Left>()}' and '{Name<Right>()}' map table 'pairs' and disagree about column 'value'."
            );
    }

    [Test]
    public async Task ASharedTableOfAnotherKey()
    {
        Declare<Odd>("keyed", [Column<Guid>("id"), Column<Guid>("code")], ["id"]);
        Declare<Even>("keyed", [Column<Guid>("id"), Column<Guid>("code")], ["code"]);

        await Assert
            .That(Refusal(Register<Odd>, Register<Even>))
            .IsEqualTo(
                $"{One}Entities '{Name<Even>()}' and '{Name<Odd>()}' map table 'keyed' and disagree about its primary key."
            );
    }

    [Test]
    public async Task AKeyOwningCollectionOfAGlobalChildOfATenantOwner()
    {
        Declare<Silo>(
            "silos",
            [Column<Guid>("id"), Column<Guid>("tenant_id")],
            tenant: "tenant_id",
            associations: OwnsKey<Silo, Grain>("silo_id")
        );

        Declare<Grain>("grains", [Column<Guid>("id")]);

        await Assert
            .That(Refusal(Register<Silo>, Register<Grain>))
            .IsEqualTo(
                $"{One}The collection '_members' of tenant-owned '{Name<Silo>()}' needs a tenant column on table 'grains' of global '{Name<Grain>()}' for its foreign key."
            );
    }

    [Test]
    public async Task TwoRelationsWithOneName()
    {
        // Table a_b with column c and table a with column b_c give the same index name.
        Declare<Under>("a_b", [Column<Guid>("id")]);
        Declare<Plain>("a", [Column<Guid>("id")]);
        Declare<Holder>("holders", [Column<Guid>("id")], associations: OwnsKey<Holder, Under>("c"));

        Declare<Keeper>(
            "keepers",
            [Column<Guid>("id")],
            associations: OwnsKey<Keeper, Plain>("b_c")
        );

        var message = Refusal(Register<Under>, Register<Plain>, Register<Holder>, Register<Keeper>);

        await Assert
            .That(message)
            .Contains(
                "- index of table 'a' and index of table 'a_b' have the same name 'a_b_c_idx'."
            );
    }

    [Test]
    public async Task ATableNamedLikeAnEnumType()
    {
        Declare<Hue>("hue", [Column<Guid>("id")]);

        var message = Refusal(Register<Hue>, catalog =>
            catalog.AddEnumColumn(NativeEnumColumn.Of(null, "hue", "id", "hue", "a"))
        );

        await Assert
            .That(message)
            .IsEqualTo($"{One}enum type 'hue' and table 'hue' have the same name 'hue'.");
    }

    [Test]
    public async Task TwoForeignKeysWithOneNameInOneTable()
    {
        // One column of a shared table references a different table for each of its entities.
        Declare<Crate>("crates", [Column<Guid>("id")]);
        Declare<Sack>("sacks", [Column<Guid>("id")]);

        Declare<Item>(
            "items",
            [Column<Guid>("id"), Column<Guid>("holder_id")],
            associations: References<Crate>("holder_id")
        );

        Declare<Other>(
            "items",
            [Column<Guid>("id"), Column<Guid>("holder_id")],
            associations: References<Sack>("holder_id")
        );

        await Assert
            .That(Refusal(Register<Item>, Register<Other>, Register<Crate>, Register<Sack>))
            .IsEqualTo(
                $"{One}foreign key of table 'items' and foreign key of table 'items' have the same name 'items_holder_id_fkey'."
            );
    }

    [Test]
    public async Task OneEnumTypeDeclaredInTwoWaysHasTheMessageOfEnumDdl()
    {
        Declare<Paint>("paints", [Column<Guid>("id")]);

        var message = Refusal(Register<Paint>, catalog =>
        {
            catalog.AddEnumColumn(NativeEnumColumn.Of(null, "paints", "id", "tone", "a"));
            catalog.AddEnumColumn(NativeEnumColumn.Of(null, "paints", "id", "tone", "b"));
        });

        await Assert
            .That(message)
            .IsEqualTo(
                $"{One}Two mappings declare the native enum type 'tone' differently: 'CREATE TYPE \"tone\" AS ENUM ('a')' and 'CREATE TYPE \"tone\" AS ENUM ('b')'."
            );
    }

    [Test]
    public async Task AMappedNameOver63BytesAndOneAt63Passes()
    {
        var fits = new string('x', 61) + "é";
        var tooLong = new string('y', 62) + "é";

        Declare<Long>("longs", [Column<Guid>("id"), Column<string>(fits), Column<string>(tooLong)]);

        await Assert
            .That(Refusal(Register<Long>))
            .IsEqualTo(
                $"{One}The name '{tooLong}' of column of table 'longs' has 64 bytes; PostgreSQL keeps 63."
            );
    }

    [Test]
    public async Task ALongSchemaTableAndTypeNameAreEachRefused()
    {
        var name = new string('n', 64);

        Declare<Wide>(name, [Column<Guid>("id"), Column<string>("kind", type: name)], schema: name);

        var message = Refusal(Register<Wide>);

        await Assert.That(message).Contains($"of schema '{name}' has 64 bytes");
        await Assert.That(message).Contains($"of table '{name}.{name}' has 64 bytes");
        await Assert.That(message).Contains($"of type '{name}' has 64 bytes");
    }

    [Test]
    public async Task AClassHierarchy()
    {
        var message = Refusal(catalog =>
        {
            catalog.Add<PaymentPersistence, Payment, Guid, PaymentSnapshot>();

            catalog.AddSubclass<Payment, CardPayment>(
                DiscriminatorFilter.Of("card", "credit_card")
            );
        });

        await Assert
            .That(message)
            .Contains(
                $"- Entity '{Name<Payment>()}' is the root of a class hierarchy, which the script does not support yet."
            );
    }

    [Test]
    public async Task TwoHierarchiesInOneTableAreBothListedWhateverTheirOrder()
    {
        var table = new ExpectedTable(TableName.From("events"), "Second");

        table.StoreHierarchy("Second");
        table.StoreHierarchy("First");

        var message = Assert.Throws<InvalidOperationException>(() =>
            SchemaRefusals.ThrowIfAny(
                PostgreSqlDialect.Instance,
                [table],
                new EnumDdlPlan(PostgreSqlDialect.Instance),
                [],
                []
            )
        );

        await Assert
            .That(message!.Message)
            .Contains(
                "(2 problems):\n- Entity 'First' is the root of a class hierarchy, which the script does not support yet.\n- Entity 'Second' is"
            );
    }

    [Test]
    public async Task AnOwnerKeyColumnThatAnotherEntityOfTheTableMapsWithAnotherType()
    {
        Declare<Shelf>(
            "shelves",
            [Column<Guid>("id")],
            associations: OwnsKey<Shelf, Jar>("shelf_id")
        );

        Declare<Jar>("jars", [Column<Guid>("id")]);
        Declare<Lid>("jars", [Column<Guid>("id"), Column<string>("shelf_id", nullable: true)]);

        await Assert
            .That(Refusal(Register<Shelf>, Register<Jar>, Register<Lid>))
            .IsEqualTo(
                $"{One}Column 'shelf_id' of table 'jars' has one type for '{Name<Lid>()}' and another for the key of a collection of '{Name<Shelf>()}'."
            );
    }

    [Test]
    public async Task TwoCollectionKeysThatGiveOneColumnTwoTypes()
    {
        var table = new ExpectedTable(TableName.From("kids"), "Kid");

        table.Add("First", Added<Guid>("owner_id"), ColumnOrigin.OwnerKey);
        table.Add("Second", Added<string>("owner_id"), ColumnOrigin.OwnerKey);

        var message = Assert.Throws<InvalidOperationException>(() =>
            SchemaRefusals.ThrowIfAny(
                PostgreSqlDialect.Instance,
                [table],
                new EnumDdlPlan(PostgreSqlDialect.Instance),
                [],
                []
            )
        );

        await Assert
            .That(message!.Message)
            .Contains(
                "Column 'owner_id' of table 'kids' has one type for 'First' and another for the key of a collection of 'Second'."
            );
    }

    [Test]
    [Arguments("kites_pkey")]
    [Arguments("kites_owner_id_idx")]
    public async Task AnEnumTypeSharesNoNameWithAnIndexOrAPrimaryKey(string type)
    {
        Declare<Pilot>(
            "pilots",
            [Column<Guid>("id")],
            associations: OwnsKey<Pilot, Kite>("owner_id")
        );

        Declare<Kite>("kites", [Column<Guid>("id")]);

        var message = Refusal(Register<Pilot>, Register<Kite>, catalog =>
            catalog.AddEnumColumn(NativeEnumColumn.Of(null, "kites", "id", type, "a"))
        );

        await Assert.That(message).IsEqualTo("no refusal");
    }

    [Test]
    public async Task AForeignKeyOverAColumnOfAnotherDatabaseType()
    {
        Declare<Species>(
            "species",
            [Column<string>("kind", type: "kind"), Column<int>("seq")],
            ["kind", "seq"]
        );

        Declare<Sighting>(
            "sightings",
            [Column<string>("kind"), Column<int>("seq")],
            ["kind"],
            associations: References<Species>("kind", "seq")
        );

        var message = Refusal(Register<Species>, Register<Sighting>, catalog =>
            catalog.AddEnumColumn(NativeEnumColumn.Of(null, "species", "kind", "kind", "a"))
        );

        await Assert
            .That(message)
            .IsEqualTo(
                $"{One}Column 'kind' of table 'sightings' is 'text' and column 'kind' of table 'species' is 'kind', so foreign key 'sightings_kind_seq_fkey' cannot reference it: the script requires one type on both sides."
            );
    }

    [Test]
    public async Task AForeignKeyOverAColumnOfAnotherProviderType()
    {
        Declare<Vault>("vaults", [Column<Guid>("id")]);

        Declare<Coin>(
            "coins",
            [Column<Guid>("id"), Column<string>("vault_id")],
            associations: References<Vault>("vault_id")
        );

        await Assert
            .That(Refusal(Register<Vault>, Register<Coin>))
            .IsEqualTo(
                $"{One}Column 'vault_id' of table 'coins' is 'text' and column 'id' of table 'vaults' is 'uuid', so foreign key 'coins_vault_id_fkey' cannot reference it: the script requires one type on both sides."
            );
    }

    [Test]
    public async Task ANativeEnumColumnOfATableThatNoMappingUses()
    {
        Declare<Known>("known", [Column<Guid>("id")]);

        var message = Refusal(Register<Known>, catalog =>
            catalog.AddEnumColumn(NativeEnumColumn.Of(null, "ghosts", "mood", "mood", "calm"))
        );

        await Assert
            .That(message)
            .IsEqualTo($"{One}The enum column 'mood' is on table 'ghosts', which no mapping uses.");
    }

    [Test]
    public async Task AnEnumCheckNameOver63Bytes()
    {
        var name = new string('c', 64);

        Declare<Checked>("checks", [Column<Guid>("id"), Column<string>("mood")]);

        var message = Refusal(Register<Checked>, catalog =>
            catalog.AddEnumColumn(TextEnumColumn.Of(null, "checks", "mood", name, "calm"))
        );

        await Assert
            .That(message)
            .IsEqualTo(
                $"{One}The name '{name}' of check of table 'checks' has 64 bytes; PostgreSQL keeps 63."
            );
    }

    [Test]
    public async Task AnEnumCheckOfATableThatNoMappingUses()
    {
        Declare<Seen>("seen", [Column<Guid>("id")]);

        var message = Refusal(Register<Seen>, catalog =>
            catalog.AddEnumColumn(
                TextEnumColumn.Of(null, "ghosts", "mood", "ghosts_mood_enum_check", "calm")
            )
        );

        await Assert
            .That(message)
            .IsEqualTo($"{One}The enum column 'mood' is on table 'ghosts', which no mapping uses.");
    }

    [Test]
    [Arguments("vault_id", "code", "vaults")]
    [Arguments("code", "id", "coins")]
    public async Task AForeignKeyOverAColumnTheScriptDoesNotCreate(
        string column,
        string target,
        string table
    )
    {
        var vaults = new ExpectedTable(TableName.From("vaults"), "Vault");
        var coins = new ExpectedTable(TableName.From("coins"), "Coin");

        vaults.Add("Vault", Added<Guid>("id"), ColumnOrigin.Mapped);
        coins.Add("Coin", Added<Guid>("vault_id"), ColumnOrigin.Mapped);
        coins.AddForeignKey(KeyColumns.Of(column), vaults.Table, KeyColumns.Of(target));

        await Assert
            .That(TableRefusal(coins, vaults))
            .IsEqualTo(
                $"{One}Column 'code' of table '{table}' is in foreign key 'coins_{column}_fkey', and the script does not create it."
            );
    }

    [Test]
    public async Task AnEnumColumnThatNoMappingCreatesOnAMappedTable()
    {
        Declare<Painted>("painted", [Column<Guid>("id"), Column<string>("mood")]);

        var message = Refusal(Register<Painted>, catalog =>
            catalog.AddEnumColumn(TextEnumColumn.Of(null, "painted", "mod", "painted_mod", "calm"))
        );

        await Assert
            .That(message)
            .IsEqualTo(
                $"{One}The enum column 'mod' of table 'painted' is a column that the script does not create."
            );
    }

    [Test]
    public async Task ProviderTypesOfOneColumnTypeShareATableAndAForeignKey()
    {
        Declare<Letter>("letters", [Column<string>("code"), Column<short>("n")], ["code", "n"]);

        Declare<Stamp>(
            "stamps",
            [Column<char>("code"), Column<byte>("n"), Column<DateTime>("at")],
            ["code"],
            associations: References<Letter>("code", "n")
        );

        Declare<Postmark>(
            "stamps",
            [Column<string>("code"), Column<sbyte>("n"), Column<DateTimeOffset>("at")],
            ["code"]
        );

        var message = Refusal(Register<Letter>, Register<Stamp>, Register<Postmark>);

        await Assert.That(message).IsEqualTo("no refusal");
    }

    [Test]
    public async Task ADialectSaysWhichNamedTypesExistWithoutBeingCreated()
    {
        Declare<Memo>("memos", [Column<Guid>("id"), Column<string>("body", type: "citext")]);

        var message = Refusal(Compile(Register<Memo>), new CitextDialect());

        await Assert.That(message).IsEqualTo("no refusal");
    }

    [Test]
    [NotInParallel]
    [Arguments("circle")]
    [Arguments("date")]
    [Arguments("jsonb")]
    [Arguments("_int4")]
    [Arguments("pg_lsn")]
    [Arguments("smallserial")]
    [Arguments("serial2")]
    [Arguments("serial")]
    [Arguments("serial4")]
    [Arguments("bigserial")]
    [Arguments("serial8")]
    public async Task ANativeEnumWithoutASchemaCannotHaveTheNameOfACatalogType(string name)
    {
        Declare<Era>("eras", [Column<string>("id", type: name)]);

        var message = Refusal(Register<Era>, catalog =>
            catalog.AddEnumColumn(NativeEnumColumn.Of(null, "eras", "id", name, "bronze"))
        );

        await Assert
            .That(message)
            .IsEqualTo(
                $"{One}The enum type '{name}' has no schema and has the name of a type of the database's catalog, which its columns would get: name it with its schema, as in 'public.{name}'."
            );
    }

    [Test]
    [NotInParallel]
    [Arguments("public.circle")]
    [Arguments("public.serial")]
    [Arguments("Date")]
    [Arguments("_mood")]
    public async Task ANativeEnumThatNoCatalogTypeHidesIsScripted(string type)
    {
        Declare<Relic>("relics", [Column<string>("id", type: type)]);

        var message = Refusal(Register<Relic>, catalog =>
            catalog.AddEnumColumn(NativeEnumColumn.Of(null, "relics", "id", type, "bronze"))
        );

        await Assert.That(message).IsEqualTo("no refusal");
    }

    [Test]
    public async Task ATableWithoutASchemaCannotHaveTheNameOfACatalogRelation()
    {
        Declare<Catalogued>("pg_class", [Column<Guid>("id")]);

        await Assert
            .That(Refusal(Register<Catalogued>))
            .IsEqualTo(
                $"{One}Table 'pg_class' has no schema and has the name of a relation of the database's catalog, which a statement finds first: give the table a schema."
            );
    }

    [Test]
    public async Task ASchemaCannotHaveANameTheDatabaseKeepsForItself()
    {
        Declare<Reserved>(
            "reserved",
            [Column<string>("id", type: "pg_catalog.mood")],
            schema: "pg_app"
        );

        var message = Refusal(Register<Reserved>, catalog =>
            catalog.AddEnumColumn(
                NativeEnumColumn.Of("pg_app", "reserved", "id", "pg_catalog.mood", "calm")
            )
        );

        await Assert
            .That(message)
            .IsEqualTo(
                "The schema creation script cannot be written (2 problems):\n"
                    + "- Schema 'pg_app' has a name that the database keeps for itself: name another.\n"
                    + "- Schema 'pg_catalog' has a name that the database keeps for itself: name another."
            );
    }

    [Test]
    public async Task TheSchemaOfTheStandardViewsIsReservedToo()
    {
        Declare<Viewed>("views", [Column<Guid>("id")], schema: "information_schema");

        await Assert
            .That(Refusal(Register<Viewed>))
            .IsEqualTo(
                $"{One}Schema 'information_schema' has a name that the database keeps for itself: name another."
            );
    }

    [Test]
    public async Task ATableThatNamesItsSchemaOrHasTheNameOfACatalogTypeIsScripted()
    {
        Declare<Qualified>("pg_class", [Column<Guid>("id")], schema: "public");
        Declare<Typed>("date", [Column<Guid>("id")]);

        await Assert.That(Refusal(Register<Qualified>, Register<Typed>)).IsEqualTo("no refusal");
    }

    [Test]
    public async Task TwoProviderTypesWithoutADefaultAreTwoTypes()
    {
        Declare<Tally>("tallies", [Column<Guid>("id"), Column<uint>("n")]);
        Declare<Total>("tallies", [Column<Guid>("id"), Column<ulong>("n")]);

        await Assert
            .That(Refusal(Register<Tally>, Register<Total>))
            .Contains(
                $"- Entities '{Name<Tally>()}' and '{Name<Total>()}' map table 'tallies' and disagree about column 'n'."
            );
    }

    [Test]
    public async Task SeveralProblemsAreListedTogetherInOrdinalOrder()
    {
        Declare<First>("zz", [Column<Guid>("id"), Column<uint>("n")]);
        Declare<Second>("aa", [Column<Guid>("id"), Column<uint>("n")]);

        await Assert
            .That(Refusal(Register<First>, Register<Second>))
            .IsEqualTo(
                "The schema creation script cannot be written (2 problems):\n"
                    + $"- Column 'n' of table 'aa' ('{Name<Second>()}') stores 'System.UInt32', which has no default database type.\n"
                    + $"- Column 'n' of table 'zz' ('{Name<First>()}') stores 'System.UInt32', which has no default database type."
            );
    }

    private static ExpectedColumn Added<T>(string name) =>
        new(name, Column<T>(name), ComparesNullability: false);

    private static string TableRefusal(params ExpectedTable[] tables)
    {
        try
        {
            SchemaRefusals.ThrowIfAny(
                PostgreSqlDialect.Instance,
                tables,
                new EnumDdlPlan(PostgreSqlDialect.Instance),
                [],
                []
            );
        }
        catch (InvalidOperationException failure)
        {
            return failure.Message;
        }

        return "no refusal";
    }

    private static string Name<T>() => typeof(T).FullName!;

    private sealed class Lone;

    private sealed class Counter;

    private sealed class Bare;

    private sealed class Left;

    private sealed class Right;

    private sealed class Odd;

    private sealed class Even;

    private sealed class Silo;

    private sealed class Grain;

    private sealed class Under;

    private sealed class Plain;

    private sealed class Holder;

    private sealed class Keeper;

    private sealed class Hue;

    private sealed class Item;

    private sealed class Crate;

    private sealed class Sack;

    private sealed class Other;

    private sealed class Paint;

    private sealed class Long;

    private sealed class Wide;

    private sealed class First;

    private sealed class Second;

    private sealed class Shelf;

    private sealed class Jar;

    private sealed class Lid;

    private sealed class Pilot;

    private sealed class Kite;

    private sealed class Seen;

    private sealed class Species;

    private sealed class Sighting;

    private sealed class Vault;

    private sealed class Coin;

    private sealed class Known;

    private sealed class Checked;

    private sealed class Note;

    private sealed class Leaflet;

    private sealed class Painted;

    private sealed class Letter;

    private sealed class Stamp;

    private sealed class Postmark;

    private sealed class Memo;

    private sealed class Era;

    private sealed class Relic;

    private sealed class Catalogued;

    private sealed class Reserved;

    private sealed class Viewed;

    private sealed class Qualified;

    private sealed class Typed;

    private sealed class Tally;

    private sealed class Total;
}
