using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Enums;
using Torpor.Sql.Schema;
using Torpor.Tests.Sessions.SchemaModelFixtures;
using TUnit.Assertions.Enums;
using static Torpor.Tests.Sessions.SchemaCreation.ScriptedSchema;

namespace Torpor.Tests.Sessions.SchemaCreation;

/// <summary>
/// The statements of a creation script (ADR-0040, Decisions 3 and 7), over hand-declared mappings.
/// Each test names its own entity types.
/// </summary>
public sealed class SchemaCreationScriptTests
{
    [Test]
    [Arguments(typeof(bool), "boolean")]
    [Arguments(typeof(byte), "smallint")]
    [Arguments(typeof(sbyte), "smallint")]
    [Arguments(typeof(short), "smallint")]
    [Arguments(typeof(int), "integer")]
    [Arguments(typeof(long), "bigint")]
    [Arguments(typeof(float), "real")]
    [Arguments(typeof(double), "double precision")]
    [Arguments(typeof(decimal), "numeric")]
    [Arguments(typeof(string), "text")]
    [Arguments(typeof(char), "text")]
    [Arguments(typeof(Guid), "uuid")]
    [Arguments(typeof(DateTime), "timestamp with time zone")]
    [Arguments(typeof(DateTimeOffset), "timestamp with time zone")]
    [Arguments(typeof(DateOnly), "date")]
    [Arguments(typeof(TimeOnly), "time without time zone")]
    [Arguments(typeof(TimeSpan), "interval")]
    [Arguments(typeof(byte[]), "bytea")]
    [Arguments(typeof(int[]), "integer[]")]
    [Arguments(typeof(string[]), "text[]")]
    [Arguments(typeof(int?[]), "integer[]")]
    [Arguments(typeof(byte[][]), "bytea[]")]
    public async Task EachProviderTypeHasOneDefaultType(Type providerType, string expected) =>
        await Assert
            .That(PostgreSqlDialect.Instance.DefaultTypeOf(providerType))
            .IsEqualTo(expected);

    [Test]
    [Arguments(typeof(uint))]
    [Arguments(typeof(uint[]))]
    [Arguments(typeof(Uri))]
    public async Task OtherProviderTypesHaveNone(Type providerType) =>
        await Assert.That(PostgreSqlDialect.Instance.DefaultTypeOf(providerType)).IsNull();

    [Test]
    public async Task ATableHasItsColumnsInMappingOrderThenTheKeyWithTheTenantFirst()
    {
        Declare<Ledger>(
            "ledgers",
            [
                Column<Guid>("id"),
                Column<string>("note", nullable: true),
                Column<string>("spec", nullable: true, type: "jsonb"),
                Column<Guid>("tenant_id"),
                Column<string>("mood", type: "moods.mood"),
            ],
            tenant: "tenant_id"
        );

        var statements = Statements(Register<Ledger>, catalog =>
            catalog.AddEnumColumn(
                NativeEnumColumn.Of(null, "ledgers", "mood", "moods.mood", "calm")
            )
        );

        await Assert
            .That(statements)
            .IsEquivalentTo(
                [
                    "CREATE SCHEMA IF NOT EXISTS \"moods\"",
                    "CREATE TYPE \"moods\".\"mood\" AS ENUM ('calm')",
                    """
                    CREATE TABLE "ledgers" (
                        "id" uuid NOT NULL,
                        "note" text,
                        "spec" "jsonb",
                        "tenant_id" uuid NOT NULL,
                        "mood" "moods"."mood" NOT NULL,
                        CONSTRAINT "ledgers_pkey" PRIMARY KEY ("tenant_id", "id")
                    )
                    """.ReplaceLineEndings("\n"),
                ],
                CollectionOrdering.Matching
            );
    }

    [Test]
    public async Task AGeneratedVersionIsNotCreated()
    {
        Declare<Stamp>("stamps", [Column<Guid>("id"), Column<uint>("xmin")]);
        Declared<Stamp>.Version = "xmin";
        Declared<Stamp>.VersionGenerated = true;

        var script = Script(Register<Stamp>).ToString();

        await Assert.That(script).DoesNotContain("xmin");
        await Assert.That(script).Contains("\"id\" uuid NOT NULL");
    }

    [Test]
    public async Task AGeneratedVersionOfASharedTableIsNotComparedBetweenItsEntities()
    {
        Declare<Seal>("seals", [Column<Guid>("id"), Column<uint>("xmin")]);
        Declared<Seal>.Version = "xmin";
        Declared<Seal>.VersionGenerated = true;
        Declare<Wax>("seals", [Column<Guid>("id"), Column<uint>("xmin", nullable: true)]);
        Declared<Wax>.Version = "xmin";
        Declared<Wax>.VersionGenerated = true;

        var script = Script(Register<Seal>, Register<Wax>).ToString();

        await Assert.That(script).DoesNotContain("xmin");
    }

    [Test]
    public async Task AMappingThatNamesPublicOnlyCreatesNoSchemaAndKeepsThePrefix()
    {
        Declare<Kite>("kites", [Column<Guid>("id")], schema: "public");

        await Assert
            .That(Statements(Register<Kite>))
            .IsEquivalentTo(
                [
                    """
                    CREATE TABLE "public"."kites" (
                        "id" uuid NOT NULL,
                        CONSTRAINT "kites_pkey" PRIMARY KEY ("id")
                    )
                    """.ReplaceLineEndings("\n"),
                ],
                CollectionOrdering.Matching
            );
    }

    [Test]
    public async Task EveryNamedSchemaButPublicIsCreated()
    {
        Declare<Drum>("drums", [Column<Guid>("id")], schema: "public");
        Declare<Flute>("flutes", [Column<Guid>("id")], schema: "band");

        // Quoted identifiers keep their case, so this is another schema than public.
        Declare<Harp>("harps", [Column<Guid>("id")], schema: "Public");

        var created = Script(Register<Drum>, Register<Flute>, Register<Harp>)
            .Statements.OfType<CreateSchemaDdl>()
            .Select(statement => statement.Schema);

        await Assert.That(created).IsEquivalentTo(["Public", "band"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task AMappingThatNamesNoSchemaCreatesNone()
    {
        Declare<Oboe>("oboes", [Column<Guid>("id")]);

        await Assert.That(Script(Register<Oboe>).Statements.OfType<CreateSchemaDdl>()).IsEmpty();
    }

    [Test]
    public async Task AnEnumTypeInPublicCreatesNoSchema()
    {
        Declare<Bell>("bells", [Column<Guid>("id"), Column<string>("tone", type: "public.tone")]);

        var statements = Statements(Register<Bell>, catalog =>
            catalog.AddEnumColumn(NativeEnumColumn.Of(null, "bells", "tone", "public.tone", "low"))
        );

        await Assert
            .That(statements[0])
            .IsEqualTo("CREATE TYPE \"public\".\"tone\" AS ENUM ('low')");
    }

    [Test]
    public async Task EveryStatementEndsWithASemicolonAndALineFeed()
    {
        Declare<Pen>("pens", [Column<Guid>("id")], schema: "desk");

        await Assert
            .That(Script(Register<Pen>).ToString())
            .IsEqualTo(
                "CREATE SCHEMA IF NOT EXISTS \"desk\";\n"
                    + "CREATE TABLE \"desk\".\"pens\" (\n    \"id\" uuid NOT NULL,\n"
                    + "    CONSTRAINT \"pens_pkey\" PRIMARY KEY (\"id\")\n);\n"
            );
    }

    [Test]
    public async Task TheGroupsComeInOrderAndEachIsSortedBySchemaTableAndName()
    {
        Declare<Zebra>(
            "zebras",
            [Column<Guid>("id"), Column<Guid>("area_id")],
            associations: References<Area>("area_id")
        );

        Declare<Herd>("herds", [Column<Guid>("id")], associations: OwnsKey<Herd, Zebra>("herd_id"));
        Declare<Area>("areas", [Column<Guid>("id")], schema: "zoo");

        var catalog = Compile(Register<Zebra>, Register<Herd>, Register<Area>);

        var kinds = catalog
            .CreationScript(PostgreSqlDialect.Instance)
            .Statements.Select(statement =>
                statement switch
                {
                    CreateSchemaDdl schema => $"schema {schema.Schema}",
                    CreateTableDdl table => $"table {table.Table}",
                    AddForeignKeyDdl key => $"fk {key.ConstraintName} -> {key.Target}",
                    CreateIndexDdl index => $"index {index.IndexName}",
                    _ => statement.Sql,
                }
            )
            .ToList();

        await Assert
            .That(kinds)
            .IsEquivalentTo(
                [
                    "schema zoo",
                    "table herds",
                    "table zebras",
                    "table zoo.areas",
                    "fk zebras_area_id_fkey -> zoo.areas",
                    "fk zebras_herd_id_fkey -> herds",
                    "index zebras_herd_id_idx",
                ],
                CollectionOrdering.Matching
            );
    }

    [Test]
    public async Task EnumTypesComeBeforeTablesAndChecksAfterWithTheTextEnumDdlGives()
    {
        Declare<Door>(
            "doors",
            [
                Column<Guid>("id"),
                Column<string>("state"),
                Column<string>("shade", type: "shade"),
                Column<string>("tint", type: "art.tint"),
            ]
        );

        var enums = new EnumColumnDefinition[]
        {
            TextEnumColumn.Of(null, "doors", "state", "doors_state_enum_check", "open", "shut"),
            NativeEnumColumn.Of(null, "doors", "tint", "art.tint", "warm"),
            NativeEnumColumn.Of(null, "doors", "shade", "shade", "dark"),
        };

        var catalog = Compile(Register<Door>, register =>
        {
            foreach (var column in enums)
            {
                register.AddEnumColumn(column);
            }
        });

        var statements = catalog.CreationScript(PostgreSqlDialect.Instance).Statements;
        var enumDdl = EnumDdlScript.For(enums, PostgreSqlDialect.Instance);

        await Assert
            .That(statements.Select(statement => statement.GetType().Name))
            .IsEquivalentTo(
                [
                    nameof(CreateSchemaDdl),
                    nameof(CreateEnumTypeDdl),
                    nameof(CreateEnumTypeDdl),
                    nameof(CreateTableDdl),
                    nameof(AddEnumConstraintDdl),
                ],
                CollectionOrdering.Matching
            );

        // No schema sorts before a schema, so "shade" comes before "art.tint".
        await Assert
            .That(statements.OfType<CreateEnumTypeDdl>().Select(type => type.Type.ToString()))
            .IsEquivalentTo(["shade", "art.tint"], CollectionOrdering.Matching);

        foreach (var expected in enumDdl)
        {
            await Assert.That(statements.Select(statement => statement.Sql)).Contains(expected.Sql);
        }
    }

    [Test]
    public async Task ASharedTableTakesItsColumnsByEntityNameNotByRegistrationThenTheOwnerKeys()
    {
        DeclarePair<Apple, Banana>("first_shared", "firsts");
        DeclarePair<Cherry, Damson>("second_shared", "seconds");

        // The slots are fixed at first use: one pair takes them in name order, the other reversed.
        var forward = Statements(Register<Apple>, Register<Banana>, Register<Owner<Apple>>);
        var reversed = Statements(Register<Damson>, Register<Cherry>, Register<Owner<Cherry>>);

        await Assert.That(Columns(forward, "first_shared")).IsEqualTo("id,a,b,firsts_id");
        await Assert.That(Columns(reversed, "second_shared")).IsEqualTo("id,a,b,seconds_id");
    }

    [Test]
    public async Task ANotNullColumnThatOneEntityOfASharedTableMapsStaysNotNull()
    {
        Declare<Elm>("trees", [Column<Guid>("id"), Column<string>("bark")]);
        Declare<Fir>("trees", [Column<Guid>("id")]);

        var script = Script(Register<Elm>, Register<Fir>).ToString();

        await Assert.That(script).Contains("\"bark\" text NOT NULL");
    }

    [Test]
    public async Task AReferenceWithinASharedTableIsAForeignKeyToThatTable()
    {
        Declare<Parent>("nodes", [Column<Guid>("id")]);

        Declare<Child>(
            "nodes",
            [Column<Guid>("id"), Column<Guid>("parent_id", nullable: true)],
            associations: References<Parent>("parent_id")
        );

        await Assert
            .That(Statements(Register<Parent>, Register<Child>))
            .Contains(
                "ALTER TABLE \"nodes\" ADD CONSTRAINT \"nodes_parent_id_fkey\" FOREIGN KEY (\"parent_id\") REFERENCES \"nodes\" (\"id\")"
            );
    }

    [Test]
    public async Task AReferenceThatNamesAnotherNumberOfColumnsThanItsTargetsKeyIsRefused()
    {
        Declare<Shelf>(
            "shelves",
            [Column<Guid>("warehouse_id"), Column<string>("code")],
            ["warehouse_id", "code"]
        );

        Declare<Parcel>(
            "parcels",
            [Column<Guid>("id"), Column<string>("shelf_code")],
            associations: References<Shelf>("shelf_code")
        );

        await Assert
            .That(() => Compile(Register<Shelf>, Register<Parcel>))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("names 1 key column(s) 'shelf_code'")
            .And.HasMessageContaining("has 2 key column(s)");
    }

    private static void DeclarePair<TFirst, TSecond>(string table, string owners)
        where TFirst : class, new()
        where TSecond : class
    {
        Declare<TFirst>(table, [Column<Guid>("id"), Column<string>("a")]);
        Declare<TSecond>(table, [Column<Guid>("id"), Column<string>("b")]);

        Declare<Owner<TFirst>>(
            owners,
            [Column<Guid>("id")],
            associations: OwnsKey<Owner<TFirst>, TFirst>($"{owners}_id")
        );
    }

    private static string Columns(System.Collections.Generic.List<string> statements, string table)
    {
        var create = statements.Single(sql =>
            sql.StartsWith($"CREATE TABLE \"{table}\"", StringComparison.Ordinal)
        );

        return string.Join(
            ',',
            create
                .Split('\n')
                .Where(line => line.StartsWith("    \"", StringComparison.Ordinal))
                .Select(line => line.Split('"')[1])
        );
    }

    private sealed class Ledger;

    private sealed class Seal;

    private sealed class Wax;

    private sealed class Stamp;

    private sealed class Pen;

    private sealed class Kite;

    private sealed class Drum;

    private sealed class Flute;

    private sealed class Harp;

    private sealed class Oboe;

    private sealed class Bell;

    private sealed class Zebra;

    private sealed class Herd;

    private sealed class Area;

    private sealed class Door;

    private sealed class Apple;

    private sealed class Banana;

    private sealed class Cherry;

    private sealed class Damson;

    private sealed class Owner<T>;

    private sealed class Elm;

    private sealed class Fir;

    private sealed class Parent;

    private sealed class Child;

    private sealed class Shelf;

    private sealed class Parcel;
}
