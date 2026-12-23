using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Reflection;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Torpor.Conversion;
using Torpor.Sessions;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Sql.Syntax;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sessions.Stateless;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions.Queries;

public sealed partial class JsonbCriteriaTests
{
    private static readonly EntityShape Shape = EntityShape.Create(
        TableName.From("orders"),
        ["id", "payload"],
        ["id"]
    );

    private static readonly EntityShape TenantShape = EntityShape.Create(
        TableName.From("tenant_orders"),
        ["id", "tenant_id", "payload"],
        ["id"],
        versionColumn: null,
        "tenant_id",
        typeof(Guid)
    );

    private static readonly Column<object, int> Id = Column<object, int>.Generated(
        Shape,
        0,
        "C0",
        static (value, sink) => sink.Add(value),
        static (reader, ordinal) => reader.GetInt32(ordinal)
    );

    private static readonly JsonObjectColumn<object, TestPayload> Payload = JsonObjectColumn<
        object,
        TestPayload
    >.Generated(Shape, 1, static () => TestJsonContext.Default.TestPayload);

    private static readonly JsonDictionaryColumn<
        object,
        Dictionary<string, string>,
        JsonTextPath<object>
    > RootDict = JsonDictionaryColumn<
        object,
        Dictionary<string, string>,
        JsonTextPath<object>
    >.Generated(
        Shape,
        1,
        static () => TestJsonContext.Default.DictionaryStringString,
        static (shape, ordinal, path) => JsonTextPath<object>.Generated(shape, ordinal, path)
    );

    private static readonly JsonStringArrayColumn<object, string[]> RootArray =
        JsonStringArrayColumn<object, string[]>.Generated(Shape, 1, static () =>
            TestJsonContext.Default.StringArray
        );

    private static readonly JsonObjectPath<object> Customer = JsonObjectPath<object>.Generated(
        Shape,
        1,
        ["customer"]
    );

    private static readonly JsonTextPath<object> Tier = JsonTextPath<object>.Generated(
        Shape,
        1,
        ["customer", "tier"]
    );

    private static readonly JsonScalarPath<object, int> Attempts = JsonScalarPath<
        object,
        int
    >.Generated(Shape, 1, ["attempts"], JsonScalarType.Int32, static (value, sink) =>
        sink.Add(value)
    );

    private static readonly JsonStringEnumPath<object, TestTier> TierEnum = JsonStringEnumPath<
        object,
        TestTier
    >.Generated(Shape, 1, ["customer", "tierEnum"], static (value, sink) =>
        sink.Add(
            value switch
            {
                TestTier.Standard => "std",
                TestTier.Gold => "gold",
                _ => throw new ArgumentOutOfRangeException(nameof(value), value, null),
            }
        )
    );

    private static readonly JsonStringArrayPath<object> Tags =
        JsonStringArrayPath<object>.Generated(Shape, 1, ["tags"]);

    private static readonly JsonDictionaryPath<object, JsonTextPath<object>> Labels =
        JsonDictionaryPath<object, JsonTextPath<object>>.Generated(
            Shape,
            1,
            ["labels"],
            static (shape, ordinal, path) => JsonTextPath<object>.Generated(shape, ordinal, path)
        );

    [Test]
    public async Task RootColumnExposesNameOfLazyMetadataAndImmutableContainsSnapshot()
    {
        var calls = 0;

        var column = JsonColumn<object, TestPayload>.Generated(Shape, 1, () =>
        {
            calls++;
            return TestJsonContext.Default.TestPayload;
        });

        await Assert.That(column.Name.ToString()).IsEqualTo(MappedName.Column(Shape, 1).ToString());
        await Assert
            .That(column.Of("o").ToString())
            .IsEqualTo(MappedName.Column(Shape, 1, "o").ToString());
        await Assert.That(calls).IsEqualTo(0);

        var probe = new TestPayload { Tier = "gold", Attempts = 2 };
        var criterion = column.Contains(probe);
        probe.Tier = "mutated";

        _ = column.Contains(new TestPayload { Tier = "silver", Attempts = 1 });

        await Assert.That(calls).IsEqualTo(1);

        var binder = new RecordingBinder();
        var query = new CriteriaDefinition<object>(new CriteriaSource(Shape)).Where(criterion);
        query.BindForTest(binder.Sink(), query.Select);

        await Assert
            .That(query.RenderSelect())
            .IsEqualTo("SELECT \"id\", \"payload\" FROM \"orders\" WHERE \"payload\" @> $1");
        await Assert
            .That(binder.Calls)
            .IsEquivalentTo(
                [
                    $"AddWithDatabaseType({{\"tier\":\"gold\",\"attempts\":2}},{JsonbDocuments.DatabaseType})",
                ],
                CollectionOrdering.Matching
            );

        await Assert.That(() => column.Contains(null!)).Throws<ArgumentNullException>();
        await Assert.That(() => column.ContainsJson(null!)).Throws<ArgumentNullException>();
    }

    [Test]
    public async Task RootColumnRejectsNullMetadataAndDoesNotCacheFactoryFailures()
    {
        var nullMetadata = JsonColumn<object, TestPayload>.Generated(Shape, 1, static () => null!);

        await Assert
            .That(() => nullMetadata.Contains(new TestPayload { Tier = "gold" }))
            .Throws<InvalidOperationException>();

        var attempts = 0;

        var flakyMetadata = JsonColumn<object, TestPayload>.Generated(Shape, 1, () =>
        {
            attempts++;

            if (attempts == 1)
            {
                throw new InvalidOperationException("transient metadata failure");
            }

            return TestJsonContext.Default.TestPayload;
        });

        await Assert
            .That(() => flakyMetadata.Contains(new TestPayload { Tier = "gold" }))
            .Throws<InvalidOperationException>();

        await Assert.That(flakyMetadata.Contains(new TestPayload { Tier = "gold" })).IsNotNull();

        await Assert.That(attempts).IsEqualTo(2);
    }

    [Test]
    public async Task ContainmentAndExistenceOperatorsRenderAndBindCorrectly()
    {
        var predicates = (Criterion<object>[])
            [
                Payload.ContainsJson("{\"tier\":\"gold\"}"),
                Payload.IsNull(),
                Payload.IsNotNull(),
                Payload.HasKey("tier"),
                Payload.HasAnyKey("tier", "region"),
                Payload.HasAnyKey(),
                Payload.HasAllKeys("tier", "attempts"),
                Payload.HasAllKeys(),
                Customer.ContainsJson("{\"tier\":\"gold\"}"),
                Customer.HasKey("tier"),
                Customer.HasAnyKey("a", "b"),
                Customer.HasAllKeys(),
                Customer.IsNull(),
                Customer.IsNotNull(),
                Tags.HasElement("vip"),
                Tags.HasAnyElement("vip", "beta"),
                Tags.HasAnyElement(),
                Tags.HasAllElements("vip", "beta"),
                Tags.HasAllElements(),
                Tags.ContainsJson("[\"vip\"]"),
                Tags.IsNull(),
                Tags.IsNotNull(),
                RootArray.HasElement("vip"),
                RootArray.HasAnyElement("vip", "beta"),
                RootArray.HasAllElements(),
                RootDict.HasKey("k"),
                RootDict.HasAnyKey("k1", "k2"),
                RootDict.HasAllKeys("k1", "k2"),
                RootDict.HasAllKeys(),
                RootDict.ContainsJson("{\"k\":\"v\"}"),
                RootDict.IsNull(),
                RootDict.IsNotNull(),
                RootDict.Entry("o'brien").Eq("v"),
                Labels.HasAnyKey("a", "b"),
                Labels.HasAllKeys("a", "b"),
                Labels.HasAllKeys(),
                Labels.ContainsJson("{\"a\":\"b\"}"),
                Labels.IsNull(),
                Labels.IsNotNull(),
            ];

        var expectedWhere = (string[])
            [
                "\"payload\" @> $1",
                "\"payload\" IS NULL",
                "\"payload\" IS NOT NULL",
                "\"payload\" ? $1",
                "\"payload\" ?| ARRAY[$1, $2]::text[]",
                "\"payload\" ?| ARRAY[]::text[]",
                "\"payload\" ?& ARRAY[$1, $2]::text[]",
                "\"payload\" ?& ARRAY[]::text[]",
                "(\"payload\"->'customer') @> $1",
                "(\"payload\"->'customer') ? $1",
                "(\"payload\"->'customer') ?| ARRAY[$1, $2]::text[]",
                "(\"payload\"->'customer') ?& ARRAY[]::text[]",
                "(\"payload\"->>'customer') IS NULL",
                "(\"payload\"->>'customer') IS NOT NULL",
                "(\"payload\"->'tags') ? $1",
                "(\"payload\"->'tags') ?| ARRAY[$1, $2]::text[]",
                "(\"payload\"->'tags') ?| ARRAY[]::text[]",
                "(\"payload\"->'tags') ?& ARRAY[$1, $2]::text[]",
                "(\"payload\"->'tags') ?& ARRAY[]::text[]",
                "(\"payload\"->'tags') @> $1",
                "(\"payload\"->>'tags') IS NULL",
                "(\"payload\"->>'tags') IS NOT NULL",
                "\"payload\" ? $1",
                "\"payload\" ?| ARRAY[$1, $2]::text[]",
                "\"payload\" ?& ARRAY[]::text[]",
                "\"payload\" ? $1",
                "\"payload\" ?| ARRAY[$1, $2]::text[]",
                "\"payload\" ?& ARRAY[$1, $2]::text[]",
                "\"payload\" ?& ARRAY[]::text[]",
                "\"payload\" @> $1",
                "\"payload\" IS NULL",
                "\"payload\" IS NOT NULL",
                "(\"payload\"->>'o''brien') = $1",
                "(\"payload\"->'labels') ?| ARRAY[$1, $2]::text[]",
                "(\"payload\"->'labels') ?& ARRAY[$1, $2]::text[]",
                "(\"payload\"->'labels') ?& ARRAY[]::text[]",
                "(\"payload\"->'labels') @> $1",
                "(\"payload\"->>'labels') IS NULL",
                "(\"payload\"->>'labels') IS NOT NULL",
            ];

        var expectedBindings = (string[])
            [
                "AddWithDatabaseType({\"tier\":\"gold\"},jsonb)",
                "",
                "",
                "Add<String>(tier)",
                "Add<String>(tier),Add<String>(region)",
                "",
                "Add<String>(tier),Add<String>(attempts)",
                "",
                "AddWithDatabaseType({\"tier\":\"gold\"},jsonb)",
                "Add<String>(tier)",
                "Add<String>(a),Add<String>(b)",
                "",
                "",
                "",
                "Add<String>(vip)",
                "Add<String>(vip),Add<String>(beta)",
                "",
                "Add<String>(vip),Add<String>(beta)",
                "",
                "AddWithDatabaseType([\"vip\"],jsonb)",
                "",
                "",
                "Add<String>(vip)",
                "Add<String>(vip),Add<String>(beta)",
                "",
                "Add<String>(k)",
                "Add<String>(k1),Add<String>(k2)",
                "Add<String>(k1),Add<String>(k2)",
                "",
                "AddWithDatabaseType({\"k\":\"v\"},jsonb)",
                "",
                "",
                "Add<String>(v)",
                "Add<String>(a),Add<String>(b)",
                "Add<String>(a),Add<String>(b)",
                "",
                "AddWithDatabaseType({\"a\":\"b\"},jsonb)",
                "",
                "",
            ];

        for (var i = 0; i < predicates.Length; i++)
        {
            var query = new CriteriaDefinition<object>(new CriteriaSource(Shape)).Where(
                predicates[i]
            );

            var binder = new RecordingBinder();
            query.BindForTest(binder.Sink(), query.Select);

            await Assert
                .That(query.RenderSelect())
                .IsEqualTo("SELECT \"id\", \"payload\" FROM \"orders\" WHERE " + expectedWhere[i]);

            await Assert.That(string.Join(",", binder.Calls)).IsEqualTo(expectedBindings[i]);
        }
    }

    [Test]
    public async Task ScalarTextAndDictionaryPathsSupportEmptyWhitespaceAndEscapedKeysInBothStyles()
    {
        var query = new CriteriaDefinition<object>(new CriteriaSource(Shape))
            .Where(Tier.Like("%gold%"))
            .Where(Attempts.Gt(3))
            .Where(Attempts.In())
            .Where(Labels.Entry("").Eq("empty"))
            .Where(Labels.Entry("   ").Ne("spaces"))
            .Where(Labels.Entry("o'brien").In("a", "b"))
            .Where(Labels.HasKey(""))
            .Where(Labels.HasKey("   "))
            .OrderBy(Attempts.Desc())
            .OrderBy(Tier.Asc());

        var positional = query.RenderSelect();

        var named = query.Render(
            new(PostgreSqlDialect.Instance, PlaceholderStyle.Named),
            query.Select
        );

        await Assert
            .That(positional)
            .IsEqualTo(
                "SELECT \"id\", \"payload\" FROM \"orders\" WHERE "
                    + "(\"payload\"->'customer'->>'tier') LIKE $1 "
                    + "AND ((\"payload\"->>'attempts')::integer) > $2 "
                    + "AND FALSE "
                    + "AND (\"payload\"->'labels'->>'') = $3 "
                    + "AND (\"payload\"->'labels'->>'   ') <> $4 "
                    + "AND (\"payload\"->'labels'->>'o''brien') IN ($5, $6) "
                    + "AND (\"payload\"->'labels') ? $7 "
                    + "AND (\"payload\"->'labels') ? $8 "
                    + "ORDER BY ((\"payload\"->>'attempts')::integer) DESC, "
                    + "(\"payload\"->'customer'->>'tier') ASC"
            );

        await Assert
            .That(named)
            .Contains("LIKE @p0")
            .And.Contains("> @p1")
            .And.Contains("IN (@p4, @p5)")
            .And.Contains("? @p6")
            .And.Contains("? @p7");

        var binder = new RecordingBinder();
        query.BindForTest(binder.Sink(), query.Select);

        await Assert
            .That(binder.Calls)
            .IsEquivalentTo(
                [
                    "Add<String>(%gold%)",
                    "Add<Int32>(3)",
                    "Add<String>(empty)",
                    "Add<String>(spaces)",
                    "Add<String>(a)",
                    "Add<String>(b)",
                    "Add<String>()",
                    "Add<String>(   )",
                ],
                CollectionOrdering.Matching
            );
    }

    [Test]
    public async Task NarrowAndUnsignedIntegersWidenWithoutExposingUnsignedDriverTypes()
    {
        var bytePath = JsonScalarPath<object, byte>.Generated(
            Shape,
            1,
            ["b"],
            JsonScalarType.Int16,
            static (value, sink) => sink.Add<short>(value)
        );

        var sbytePath = JsonScalarPath<object, sbyte>.Generated(
            Shape,
            1,
            ["sb"],
            JsonScalarType.Int16,
            static (value, sink) => sink.Add<short>(value)
        );

        var ushortPath = JsonScalarPath<object, ushort>.Generated(
            Shape,
            1,
            ["us"],
            JsonScalarType.Int32,
            static (value, sink) => sink.Add<int>(value)
        );

        var uintPath = JsonScalarPath<object, uint>.Generated(
            Shape,
            1,
            ["ui"],
            JsonScalarType.Int64,
            static (value, sink) => sink.Add<long>(value)
        );

        var query = new CriteriaDefinition<object>(new CriteriaSource(Shape))
            .Where(bytePath.Eq(7))
            .Where(sbytePath.Le(-3))
            .Where(ushortPath.Ge(500))
            .Where(uintPath.Lt(uint.MaxValue));

        var binder = new RecordingBinder();
        query.BindForTest(binder.Sink(), query.Select);

        await Assert
            .That(binder.Calls)
            .IsEquivalentTo(
                ["Add<Int16>(7)", "Add<Int16>(-3)", "Add<Int32>(500)", "Add<Int64>(4294967295)"],
                CollectionOrdering.Matching
            );

        await Assert
            .That(query.RenderSelect())
            .Contains("::smallint")
            .And.Contains("::integer")
            .And.Contains("::bigint");
    }

    [Test]
    public async Task StringEnumPathValidatesUndefinedValuesAndOmitsOrderingAndRangeMethods()
    {
        var binder = new RecordingBinder();

        var query = new CriteriaDefinition<object>(new CriteriaSource(Shape))
            .Where(TierEnum.Eq(TestTier.Gold))
            .Where(TierEnum.Ne(TestTier.Standard))
            .Where(TierEnum.In(TestTier.Standard, TestTier.Gold))
            .Where(TierEnum.In())
            .Where(TierEnum.Like("g%"))
            .Where(TierEnum.IsNull())
            .Where(TierEnum.IsNotNull());

        query.BindForTest(binder.Sink(), query.Select);

        await Assert
            .That(binder.Calls)
            .IsEquivalentTo(
                [
                    "Add<String>(gold)",
                    "Add<String>(std)",
                    "Add<String>(std)",
                    "Add<String>(gold)",
                    "Add<String>(g%)",
                ],
                CollectionOrdering.Matching
            );

        var eqError = await Assert
            .That(() => TierEnum.Eq((TestTier)999))
            .Throws<ArgumentOutOfRangeException>();

        await Assert.That(eqError!.ParamName).IsEqualTo("value");

        var neError = await Assert
            .That(() => TierEnum.Ne((TestTier)999))
            .Throws<ArgumentOutOfRangeException>();

        await Assert.That(neError!.ParamName).IsEqualTo("value");

        var inError = await Assert
            .That(() => TierEnum.In(TestTier.Gold, (TestTier)999))
            .Throws<ArgumentOutOfRangeException>();

        await Assert.That(inError!.ParamName).IsEqualTo("values");

        var methodNames = typeof(JsonStringEnumPath<object, TestTier>)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(method => method.Name)
            .ToArray();

        await Assert.That(methodNames).DoesNotContain("Lt");
        await Assert.That(methodNames).DoesNotContain("Le");
        await Assert.That(methodNames).DoesNotContain("Gt");
        await Assert.That(methodNames).DoesNotContain("Ge");
        await Assert.That(methodNames).DoesNotContain("Asc");
        await Assert.That(methodNames).DoesNotContain("Desc");
    }

    [Test]
    public async Task RejectsInvalidDescriptorArgumentsAndNullOperators()
    {
        var bindInt = static (int value, ParameterSink sink) => sink.Add(value);
        var typeInfo = static () => TestJsonContext.Default.TestPayload;

        var entryFactory = static (EntityShape shape, int ordinal, string[] path) =>
            JsonTextPath<object>.Generated(shape, ordinal, path);

        await Assert
            .That(() => JsonColumn<object, TestPayload>.Generated(null!, 0, typeInfo))
            .Throws<ArgumentNullException>();

        await Assert
            .That(() => JsonColumn<object, TestPayload>.Generated(Shape, -1, typeInfo))
            .Throws<ArgumentOutOfRangeException>();

        await Assert
            .That(() => JsonColumn<object, TestPayload>.Generated(Shape, 2, typeInfo))
            .Throws<ArgumentOutOfRangeException>();

        await Assert
            .That(() => JsonColumn<object, TestPayload>.Generated(Shape, 1, null!))
            .Throws<ArgumentNullException>();

        await Assert
            .That(() =>
                JsonScalarPath<object, int>.Generated(Shape, 1, ["a"], (JsonScalarType)999, bindInt)
            )
            .Throws<ArgumentOutOfRangeException>();

        await Assert
            .That(() =>
                JsonScalarPath<object, int>.Generated(Shape, 1, [], JsonScalarType.Int32, bindInt)
            )
            .Throws<ArgumentException>();

        await Assert
            .That(() =>
                JsonScalarPath<object, int>.Generated(Shape, 1, ["a"], JsonScalarType.Int32, null!)
            )
            .Throws<ArgumentNullException>();

        await Assert
            .That(() =>
                JsonDictionaryPath<object, JsonTextPath<object>>.Generated(Shape, 1, ["d"], null!)
            )
            .Throws<ArgumentNullException>();

        await Assert
            .That(() =>
                JsonDictionaryColumn<
                    object,
                    Dictionary<string, string>,
                    JsonTextPath<object>
                >.Generated(
                    Shape,
                    1,
                    static () => TestJsonContext.Default.DictionaryStringString,
                    null!
                )
            )
            .Throws<ArgumentNullException>();

        await Assert
            .That(() => JsonObjectPath<object>.Generated(Shape, 1, ["bad\0"]))
            .Throws<ArgumentException>();

        await Assert
            .That(() => JsonStringArrayPath<object>.Generated(Shape, 1, [null!]))
            .Throws<ArgumentException>();

        await Assert
            .That(() => JsonStringEnumPath<object, TestTier>.Generated(Shape, 1, ["e"], null!))
            .Throws<ArgumentNullException>();

        await Assert
            .That(() => new Order<object>(Shape, 1, null!, JsonScalarType.Int32, descending: false))
            .Throws<ArgumentNullException>();

        await Assert
            .That(() => new Order<object>(Shape, 1, ["a"], (JsonScalarType)999, descending: true))
            .Throws<ArgumentOutOfRangeException>();

        await Assert.That(() => Customer.ContainsJson(null!)).Throws<ArgumentNullException>();
        await Assert.That(() => Tags.ContainsJson(null!)).Throws<ArgumentNullException>();
        await Assert.That(() => Labels.ContainsJson(null!)).Throws<ArgumentNullException>();
        await Assert.That(() => Tier.Like(null!)).Throws<ArgumentNullException>();
        await Assert.That(() => TierEnum.Like(null!)).Throws<ArgumentNullException>();
        await Assert.That(entryFactory(Shape, 1, ["ok"])).IsNotNull();
    }

    [Test]
    public async Task RejectsInvalidKeysPathsShapeMismatchAndKeepsBranchesImmutable()
    {
        var other = EntityShape.Create(TableName.From("orders"), ["id", "payload"], ["id"]);
        var foreign = new CriteriaDefinition<object>(new CriteriaSource(other));

        await Assert.That(() => foreign.Where(Tier.Eq("gold"))).Throws<InvalidOperationException>();
        await Assert.That(() => foreign.Where(Tier.IsNull())).Throws<InvalidOperationException>();
        await Assert.That(() => foreign.Where(Tier.In("gold"))).Throws<InvalidOperationException>();
        await Assert
            .That(() => foreign.Where(Payload.ContainsJson("{}")))
            .Throws<InvalidOperationException>();
        await Assert
            .That(() => foreign.Where(Payload.HasKey("a")))
            .Throws<InvalidOperationException>();
        await Assert
            .That(() => foreign.Where(Payload.HasAnyKey("a")))
            .Throws<InvalidOperationException>();
        await Assert
            .That(() => foreign.Where(Payload.HasAllKeys("a")))
            .Throws<InvalidOperationException>();
        await Assert
            .That(() => foreign.OrderBy(Attempts.Asc()))
            .Throws<InvalidOperationException>();
        await Assert.That(() => foreign.OrderBy(Tier.Desc())).Throws<InvalidOperationException>();

        await Assert.That(() => Payload.HasKey(null!)).Throws<ArgumentNullException>();
        await Assert.That(() => Payload.HasKey("bad\0key")).Throws<ArgumentException>();
        await Assert.That(() => Payload.HasAnyKey("a", null!)).Throws<ArgumentException>();
        await Assert.That(() => Payload.HasAllKeys("bad\0key")).Throws<ArgumentException>();
        await Assert.That(() => Labels.Entry(null!)).Throws<ArgumentNullException>();
        await Assert.That(() => Labels.Entry("bad\0key")).Throws<ArgumentException>();
        await Assert.That(() => Tags.HasElement(null!)).Throws<ArgumentNullException>();
        await Assert.That(() => Tags.HasElement("bad\0el")).Throws<ArgumentException>();
        await Assert.That(() => Tier.Eq(null!)).Throws<ArgumentNullException>();
        await Assert.That(() => Tier.In("a", null!)).Throws<ArgumentNullException>();

        var path = new[] { "a" };
        var copied = JsonTextPath<object>.Generated(Shape, 1, path);
        path[0] = "mutated";

        await Assert
            .That(
                new CriteriaDefinition<object>(new CriteriaSource(Shape))
                    .Where(copied.Eq("v"))
                    .RenderSelect()
            )
            .Contains("\"payload\"->>'a'");

        var generatedObject = JsonObjectPath<object>.Generated(Shape, 1, ["owned"]);
        var generatedScalar = JsonScalarPath<object, int>.Generated(
            Shape,
            1,
            ["n"],
            JsonScalarType.Int32,
            static (value, sink) => sink.Add(value)
        );
        var generatedEnum = JsonStringEnumPath<object, TestTier>.Generated(
            Shape,
            1,
            ["e"],
            static (value, sink) => sink.Add(value.ToString())
        );
        var generatedArray = JsonStringArrayPath<object>.Generated(Shape, 1, ["arr"]);
        var generatedDict = JsonDictionaryPath<object, JsonTextPath<object>>.Generated(
            Shape,
            1,
            ["dict"],
            static (s, o, p) => JsonTextPath<object>.Generated(s, o, p)
        );

        await Assert.That(generatedObject.HasKey("k")).IsNotNull();
        await Assert.That(generatedScalar.Eq(1)).IsNotNull();
        await Assert.That(generatedEnum.Eq(TestTier.Gold)).IsNotNull();
        await Assert.That(generatedArray.HasElement("x")).IsNotNull();
        await Assert.That(generatedDict.Entry("k").Eq("v")).IsNotNull();

        var root = new CriteriaDefinition<object>(new CriteriaSource(Shape)).Where(Id.Eq(1));
        var branch = root.Where(Attempts.Gt(2)).OrderBy(Attempts.Desc()).Skip(5).Take(10);
        var selectBinder = new RecordingBinder();
        branch.BindForTest(selectBinder.Sink(), branch.Select);

        var countBinder = new RecordingBinder();
        branch.BindForTest(countBinder.Sink(), branch.Count);

        await Assert
            .That(root.RenderSelect())
            .IsEqualTo("SELECT \"id\", \"payload\" FROM \"orders\" WHERE \"id\" = $1");

        await Assert
            .That(branch.RenderSelect())
            .IsEqualTo(
                "SELECT \"id\", \"payload\" FROM \"orders\" "
                    + "WHERE \"id\" = $1 AND ((\"payload\"->>'attempts')::integer) > $2 "
                    + "ORDER BY ((\"payload\"->>'attempts')::integer) DESC "
                    + "LIMIT $3 OFFSET $4"
            );

        await Assert
            .That(selectBinder.Calls)
            .IsEquivalentTo(
                ["Add<Int32>(1)", "Add<Int32>(2)", "Add<Int32>(10)", "Add<Int32>(5)"],
                CollectionOrdering.Matching
            );

        await Assert
            .That(branch.RenderCount())
            .IsEqualTo(
                "SELECT COUNT(*) FROM \"orders\" WHERE \"id\" = $1 AND ((\"payload\"->>'attempts')::integer) > $2"
            );

        await Assert
            .That(countBinder.Calls)
            .IsEquivalentTo(["Add<Int32>(1)", "Add<Int32>(2)"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task WorksThroughSessionStatelessSessionAndTenantComposition()
    {
        var widgetShape = WidgetPersistence.Shape;
        var widgetTier = JsonTextPath<Widget>.Generated(widgetShape, 1, ["tier"]);

        var widgetAttempts = JsonScalarPath<Widget, int>.Generated(
            widgetShape,
            1,
            ["attempts"],
            JsonScalarType.Int32,
            static (value, sink) => sink.Add(value)
        );

        var sessionTexts = new List<string>();
        var sessionBinder = new RecordingBinder();

        var driver = new ScriptedDriver
        {
            ReaderFor = command =>
            {
                sessionTexts.Add(command.CommandText);

                var table = new DataTable();
                table.Columns.Add("id", typeof(string));
                table.Columns.Add("name", typeof(string));
                table.Rows.Add("w-1", "{\"tier\":\"gold\",\"attempts\":3}");

                return table.CreateDataReader();
            },
        };

        var factory = SessionFactory.Create(
            new DatabaseProvider(
                PostgreSqlDialect.Instance,
                sessionBinder,
                new ScriptedDataSource(driver)
            ),
            catalog => catalog.Add<WidgetPersistence, Widget, string, WidgetSnapshot>()
        );

        using (var session = factory.OpenSession())
        {
            session.FlushMode = FlushMode.Manual;

            var rows = session
                .Query<Widget>()
                .Where(widgetTier.Eq("gold"))
                .Where(widgetAttempts.Ge(2))
                .OrderBy(widgetAttempts.Desc())
                .List();

            await Assert.That(rows.Count).IsEqualTo(1);

            await Assert
                .That(sessionTexts[0])
                .Contains("(\"name\"->>'tier') = $1 AND ((\"name\"->>'attempts')::integer) >= $2")
                .And.Contains("ORDER BY ((\"name\"->>'attempts')::integer) DESC");

            await Assert
                .That(sessionBinder.Calls)
                .IsEquivalentTo(
                    ["Add<String>(gold)", "Add<Int32>(2)"],
                    CollectionOrdering.Matching
                );
        }

        var statelessWorld = new StatelessWorld();
        statelessWorld.ReturnsCrates((1, "{\"tier\":\"vip\"}", 2, null));
        var crateTier = JsonTextPath<Crate>.Generated(CrateColumns.Title.Shape, 1, ["tier"]);

        var crateAttempts = JsonScalarPath<Crate, int>.Generated(
            CrateColumns.Title.Shape,
            2,
            ["attempts"],
            JsonScalarType.Int32,
            static (value, sink) => sink.Add(value)
        );

        await using (var stateless = statelessWorld.Open())
        {
            var rows = await stateless
                .Query<Crate>()
                .Where(crateTier.Eq("vip"))
                .OrderBy(crateAttempts.Asc())
                .ListAsync();

            await Assert.That(rows.Count).IsEqualTo(1);

            await Assert
                .That(statelessWorld.Texts[0])
                .Contains("(\"title\"->>'tier') = $1")
                .And.Contains("ORDER BY ((\"version\"->>'attempts')::integer) ASC");

            await Assert
                .That(statelessWorld.Binder.Calls)
                .IsEquivalentTo(["Add<String>(vip)"], CollectionOrdering.Matching);
        }

        var tenantPayload = JsonObjectColumn<object, TestPayload>.Generated(
            TenantShape,
            2,
            static () => TestJsonContext.Default.TestPayload
        );

        var tenantTier = JsonTextPath<object>.Generated(TenantShape, 2, ["customer", "tier"]);

        var tenantQuery = new CriteriaDefinition<object>(new CriteriaSource(TenantShape)).Where(
            Restrictions.Or(tenantTier.Eq("gold"), tenantPayload.HasAnyKey("priority", "vip"))
        );

        var rendered = tenantQuery.Render(
            new(
                PostgreSqlDialect.Instance,
                PlaceholderStyle.Positional,
                new CriteriaSource(TenantShape)
            ),
            tenantQuery.Select
        );

        await Assert
            .That(rendered)
            .IsEqualTo(
                "SELECT \"id\", \"tenant_id\", \"payload\" FROM \"tenant_orders\" "
                    + "WHERE ((\"payload\"->'customer'->>'tier') = $1 "
                    + "OR \"payload\" ?| ARRAY[$2, $3]::text[]) "
                    + "AND \"tenant_id\" = $4"
            );

        var tenantId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var tenantBinder = new RecordingBinder();
        var tenantSink = tenantBinder.Sink();

        tenantQuery.BindPredicate(tenantSink);
        tenantSink.Add(tenantId);
        tenantQuery.Select.Bind(tenantSink);

        await Assert
            .That(tenantBinder.Calls)
            .IsEquivalentTo(
                [
                    "Add<String>(gold)",
                    "Add<String>(priority)",
                    "Add<String>(vip)",
                    $"Add<Guid>({tenantId})",
                ],
                CollectionOrdering.Matching
            );
    }

    internal enum TestTier
    {
        Standard,
        Gold,
    }

    internal sealed class TestPayload
    {
        public string? Tier { get; set; }

        public int Attempts { get; set; }
    }

    [JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
    [JsonSerializable(typeof(TestPayload))]
    [JsonSerializable(typeof(Dictionary<string, string>))]
    [JsonSerializable(typeof(string[]))]
    private sealed partial class TestJsonContext : JsonSerializerContext;
}
