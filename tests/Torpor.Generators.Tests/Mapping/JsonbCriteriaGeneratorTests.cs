using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Torpor.Generators.Mapping;
using Torpor.Generators.Mapping.Documents;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// ADR-0037 Slice 3: generator JSON schema extraction, bottom-up deduplicated nested criteria
/// descriptors, naming-policy parity, incremental caching, half-typed resilience, and diagnostics
/// <c>TORP0210</c>–<c>TORP0219</c>.
/// </summary>
public sealed class JsonbCriteriaGeneratorTests
{
    private static readonly string[] NamingInputs =
    [
        "",
        "a",
        "A",
        "ID",
        "Id",
        "URLValue",
        "Xml2Json",
        "GetHTTPResponseCode",
        "A_B",
        "fooBar",
        "FOO_BAR",
        "AlreadyLower",
        "FooBar2Baz",
        "Item1Name",
        "HTMLParser",
        "IOError",
        "APIKey",
        "Foo bar",
        "Foo-Bar",
        "aBC",
        "ABc",
        "Foo__Bar",
        "Foo   Bar",
        "123Abc",
        "A1B2",
        "IsURLReady",
        "X",
        "XY",
        "XYz",
        "X_y",
        "FooBAR",
        "FOOBar",
    ];

    [Test]
    [Arguments(1, "CamelCase")]
    [Arguments(2, "SnakeCaseLower")]
    [Arguments(3, "SnakeCaseUpper")]
    [Arguments(4, "KebabCaseLower")]
    [Arguments(5, "KebabCaseUpper")]
    [Arguments(0, "Unspecified")]
    public async Task NamingPolicyMatchesSystemTextJson(int policyValue, string policyName)
    {
        var expectedPolicy = policyName switch
        {
            "CamelCase" => JsonNamingPolicy.CamelCase,
            "SnakeCaseLower" => JsonNamingPolicy.SnakeCaseLower,
            "SnakeCaseUpper" => JsonNamingPolicy.SnakeCaseUpper,
            "KebabCaseLower" => JsonNamingPolicy.KebabCaseLower,
            "KebabCaseUpper" => JsonNamingPolicy.KebabCaseUpper,
            _ => null,
        };

        foreach (var input in NamingInputs)
        {
            var expected = expectedPolicy is null ? input : expectedPolicy.ConvertName(input);

            var actual = JsonNamingPolicyTransform.Apply(
                input,
                (JsonKnownNamingPolicyKind)policyValue
            );

            await Assert.That(actual).IsEqualTo(expected).Because($"{policyName}({input})");
        }
    }

    [Test]
    public async Task EmitsCompleteTypedDescriptorGraphWithWideningEnumMappingAndCompiles()
    {
        const string source = """
            #pragma warning disable CS0169, CS0414, CS0649

            using System;
            using System.Collections.Generic;
            using System.Text.Json.Serialization;
            using Torpor.Mapping;

            namespace Shop;

            public enum NumericByteEnum : byte { Low = 1, High = 2 }
            public enum NumericUShortEnum : ushort { Small = 1, Large = 2 }
            public enum NumericUIntEnum : uint { One = 1, Two = 2 }
            public enum StringTier
            {
                Standard,
                [JsonStringEnumMemberName("gold-vip")]
                Gold,
            }

            public sealed class CustomerProfile
            {
                public string Tier { get; set; } = "";
                [JsonPropertyName("contact_email")]
                public string? Email { get; set; }
                [JsonIgnore]
                public string IgnoredAlways { get; set; } = "";
                [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
                public string? Note { get; set; }
                [JsonInclude]
                public int SecretRead { private get; set; }
                [JsonInclude]
                public string IncludedField = "";
                private string HiddenField = "";
                [JsonInclude]
                private string HiddenProp { get; set; } = "";
                public string this[int index] => "";
            }

            public class BasePayload
            {
                public virtual string Shared { get; set; } = "base";
            }

            public sealed class OrderPayload : BasePayload
            {
                public override string Shared { get; set; } = "derived";
                public CustomerProfile Customer { get; set; } = new();
                public byte ByteVal { get; set; }
                public sbyte SByteVal { get; set; }
                public short ShortVal { get; set; }
                public ushort UShortVal { get; set; }
                public int IntVal { get; set; }
                public uint UIntVal { get; set; }
                public long LongVal { get; set; }
                public decimal DecVal { get; set; }
                public float FloatVal { get; set; }
                public double DoubleVal { get; set; }
                public bool BoolVal { get; set; }
                public Guid GuidVal { get; set; }
                public DateTimeOffset DtoVal { get; set; }
                public DateTime DtVal { get; set; }
                public DateOnly DateVal { get; set; }
                public TimeOnly TimeVal { get; set; }
                public NumericByteEnum ByteEnum { get; set; }
                public NumericUShortEnum UShortEnum { get; set; }
                public NumericUIntEnum UIntEnum { get; set; }
                [JsonConverter(typeof(JsonStringEnumConverter<StringTier>))]
                public StringTier TierEnum { get; set; }
                public string[] Tags { get; set; } = [];
                public List<string> MoreTags { get; set; } = [];
                public Dictionary<string, string> Labels { get; set; } = new();
                public Dictionary<string, CustomerProfile> Contacts { get; set; } = new();
                public Dictionary<string, Dictionary<string, int>> NestedCounters { get; set; } = new();
                public string @record { get; set; } = "";
            }

            public readonly record struct Pin(int X, int Y);

            public sealed class Order
            {
                private Guid _id;
                private OrderPayload _payload = new();
                private Dictionary<string, int> _counters = new();
                private List<Pin> _pins = [];
            }

            [JsonSourceGenerationOptions(
                PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
                IncludeFields = true
            )]
            [JsonSerializable(typeof(OrderPayload))]
            [JsonSerializable(typeof(Dictionary<string, int>))]
            [JsonSerializable(typeof(List<Pin>))]
            public sealed partial class AppJsonContext : JsonSerializerContext;

            public sealed class OrderMapping : ClassMapping<Order>
            {
                public OrderMapping()
                {
                    Table("orders");
                    Id<Guid>("_id");
                    Field<OrderPayload>("_payload").AsJsonb(AppJsonContext.Default.OrderPayload);
                    Field<Dictionary<string, int>>("_counters").AsJsonb(AppJsonContext.Default.DictionaryStringInt32);
                    Field<List<Pin>>("_pins").AsJsonb(AppJsonContext.Default.ListPin);
                }
            }
            """;

        var stub = ContextStub(
            "Shop",
            "AppJsonContext",
            ("OrderPayload", "OrderPayload"),
            ("Dictionary<string, int>", "DictionaryStringInt32"),
            ("List<Pin>", "ListPin")
        );

        var (run, output) = RunSingle(source, stub);

        await Assert.That(BlockingIds(run)).IsEmpty();
        await Assert.That(CompilerErrors(output)).IsEmpty();

        var columns = ColumnsOf(run, "OrderMapping.Columns.g.cs");

        await Assert.That(columns).Contains("JsonObjectColumn<");
        await Assert.That(columns).Contains("JsonDictionaryColumn<");
        await Assert.That(columns).Contains("JsonStringArrayPath<");
        await Assert.That(columns).Contains("JsonColumn<");
        await Assert
            .That(columns)
            .DoesNotContain("public static readonly Payload_Shop_CustomerProfileJsonPath");
        await Assert.That(columns).Contains("public readonly Payload_Shop_CustomerProfileJsonPath");
        await Assert.That(columns).Contains("[\"customer\"]");
        await Assert.That(columns).Contains("[.. __path, \"tier\"]");
        await Assert.That(columns).Contains("[.. __path, \"contact_email\"]");
        await Assert.That(columns).DoesNotContain("IgnoredAlways");
        await Assert.That(columns).Contains("Note");
        await Assert.That(columns).Contains("SecretRead");
        await Assert.That(columns).Contains("IncludedField");
        await Assert.That(columns).DoesNotContain("HiddenField");
        await Assert.That(columns).DoesNotContain("HiddenProp");
        await Assert.That(columns).Contains("[\"shared\"]");
        await Assert.That(columns).Contains("@record");

        await Assert
            .That(columns)
            .Contains(
                "JsonScalarType.Int16, static (value, sink) => sink.Add<short>((short)value)"
            );
        await Assert
            .That(columns)
            .Contains("JsonScalarType.Int32, static (value, sink) => sink.Add<int>((int)value)");
        await Assert
            .That(columns)
            .Contains("JsonScalarType.Int64, static (value, sink) => sink.Add<long>((long)value)");
        await Assert.That(columns).Contains("global::Shop.StringTier.Gold => \"gold-vip\"");
        await Assert.That(columns).Contains("global::System.ArgumentOutOfRangeException");
        await Assert
            .That(columns)
            .Contains("JsonStringEnumPath<global::Shop.Order, global::Shop.StringTier>");
    }

    [Test]
    public async Task DiamondDagReusesIdenticalShapesAndAvoidsNameCollisions()
    {
        const string source = """
            #pragma warning disable CS0169, CS0414, CS0649

            using System;
            using System.Text.Json.Serialization;
            using Torpor.Mapping;

            namespace Billing { public sealed class Address { public string City { get; set; } = ""; } }
            namespace Shipping { public sealed class Address { public string Zip { get; set; } = ""; } }

            namespace Shop
            {
                public sealed class Envelope
                {
                    public Billing.Address BillTo { get; set; } = new();
                    public Billing.Address ReturnTo { get; set; } = new();
                    public Shipping.Address ShipTo { get; set; } = new();
                }

                public sealed class Order
                {
                    private Guid _id;
                    private Envelope _payload = new();
                    private string _payload_Shop_EnvelopeJsonColumn = "";
                }

                [JsonSerializable(typeof(Envelope))]
                public sealed partial class AppJsonContext : JsonSerializerContext;

                public sealed class OrderMapping : ClassMapping<Order>
                {
                    public OrderMapping()
                    {
                        Table("orders");
                        Id<Guid>("_id");
                        Field<Envelope>("_payload").AsJsonb(AppJsonContext.Default.Envelope);
                        Field<string>("_payload_Shop_EnvelopeJsonColumn");
                    }
                }
            }
            """;

        var (run, output) = RunSingle(
            source,
            ContextStub("Shop", "AppJsonContext", ("Envelope", "Envelope"))
        );

        await Assert.That(BlockingIds(run)).IsEmpty();
        await Assert.That(CompilerErrors(output)).IsEmpty();

        var columns = ColumnsOf(run, "OrderMapping.Columns.g.cs");

        await Assert
            .That(Count(columns, "public sealed class Payload_Billing_AddressJsonPath"))
            .IsEqualTo(1);
        await Assert
            .That(Count(columns, "public readonly Payload_Billing_AddressJsonPath"))
            .IsEqualTo(2);
        await Assert.That(columns).Contains("public sealed class Payload_Shipping_AddressJsonPath");
        await Assert
            .That(columns)
            .Contains("public sealed class Payload_Shop_EnvelopeJsonColumn_2");
    }

    [Test]
    public async Task SameDocumentTypeWithTwoContextsGetsDistinctWireNames()
    {
        const string source = """
            #pragma warning disable CS0169, CS0414, CS0649

            using System;
            using System.Text.Json.Serialization;
            using Torpor.Mapping;

            namespace Shop;

            public sealed class SharedDoc { public string FirstName { get; set; } = ""; }
            public sealed class CamelEntity { private Guid _id; private SharedDoc _doc = new(); }
            public sealed class SnakeEntity { private Guid _id; private SharedDoc _doc = new(); }

            [JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
            [JsonSerializable(typeof(SharedDoc))]
            public sealed partial class CamelContext : JsonSerializerContext;

            [JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
            [JsonSerializable(typeof(SharedDoc))]
            public sealed partial class SnakeContext : JsonSerializerContext;

            public sealed class CamelEntityMapping : ClassMapping<CamelEntity>
            {
                public CamelEntityMapping()
                {
                    Table("camel_entities");
                    Id<Guid>("_id");
                    Field<SharedDoc>("_doc").AsJsonb(CamelContext.Default.SharedDoc);
                }
            }

            public sealed class SnakeEntityMapping : ClassMapping<SnakeEntity>
            {
                public SnakeEntityMapping()
                {
                    Table("snake_entities");
                    Id<Guid>("_id");
                    Field<SharedDoc>("_doc").AsJsonb(SnakeContext.Default.SharedDoc);
                }
            }
            """;

        var (run, output) = RunSingle(
            source,
            ContextStub("Shop", "CamelContext", ("SharedDoc", "SharedDoc")),
            ContextStub("Shop", "SnakeContext", ("SharedDoc", "SharedDoc"))
        );

        await Assert.That(BlockingIds(run)).IsEmpty();
        await Assert.That(CompilerErrors(output)).IsEmpty();
        await Assert
            .That(ColumnsOf(run, "CamelEntityMapping.Columns.g.cs"))
            .Contains("[\"firstName\"]");
        await Assert
            .That(ColumnsOf(run, "SnakeEntityMapping.Columns.g.cs"))
            .Contains("[\"first_name\"]");
    }

    [Test]
    public async Task ReportsNonBlockingTorp0210ForCustomConverterAndPreserveReferences()
    {
        const string source = """
            #pragma warning disable CS0169, CS0414, CS0649

            using System;
            using System.Text.Json;
            using System.Text.Json.Serialization;
            using Torpor.Mapping;

            namespace Shop;

            public sealed class CustomBox { public int X { get; set; } }
            public sealed class CustomBoxConverter : JsonConverter<CustomBox>
            {
                public override CustomBox Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) => new();
                public override void Write(Utf8JsonWriter w, CustomBox v, JsonSerializerOptions o) { }
            }

            public sealed class Doc
            {
                [JsonConverter(typeof(CustomBoxConverter))]
                public CustomBox Box { get; set; } = new();
                public string Label { get; set; } = "";
            }

            public sealed class Item { private Guid _id; private Doc _doc = new(); private Doc _refDoc = new(); }

            [JsonSerializable(typeof(Doc))]
            public sealed partial class Ctx : JsonSerializerContext;

            [JsonSourceGenerationOptions(ReferenceHandler = JsonKnownReferenceHandler.Preserve)]
            [JsonSerializable(typeof(Doc))]
            public sealed partial class PreserveCtx : JsonSerializerContext;

            public sealed class ItemMapping : ClassMapping<Item>
            {
                public ItemMapping()
                {
                    Table("items");
                    Id<Guid>("_id");
                    Field<Doc>("_doc").AsJsonb(Ctx.Default.Doc);
                    Field<Doc>("_refDoc").AsJsonb(PreserveCtx.Default.Doc);
                }
            }
            """;

        var (run, output) = RunSingle(
            source,
            ContextStub("Shop", "Ctx", ("Doc", "Doc")),
            ContextStub("Shop", "PreserveCtx", ("Doc", "Doc"))
        );

        await Assert.That(BlockingIds(run)).IsEmpty();
        await Assert.That(CompilerErrors(output)).IsEmpty();
        await Assert.That(Ids(run).Count(id => id == "TORP0210")).IsGreaterThanOrEqualTo(2);
        await AssertAllNonBlockingInfo(run, "TORP0210");

        var columns = ColumnsOf(run, "ItemMapping.Columns.g.cs");
        await Assert.That(columns).Contains("Label");
        await Assert.That(columns).DoesNotContain("Box");
    }

    [Test]
    public async Task ReportsNonBlockingTorp0211ForStaticJsonTypeInfo()
    {
        const string source = """
            #pragma warning disable CS0169, CS0414, CS0649

            using System;
            using System.Text.Json;
            using System.Text.Json.Serialization.Metadata;
            using Torpor.Mapping;

            namespace Shop;

            public sealed class Doc { public string Name { get; set; } = ""; }
            public static class Holders
            {
                public static JsonTypeInfo<Doc> Doc { get; } = JsonTypeInfo.CreateJsonTypeInfo<Doc>(new JsonSerializerOptions());
            }
            public sealed class Item { private Guid _id; private Doc _doc = new(); }

            public sealed class ItemMapping : ClassMapping<Item>
            {
                public ItemMapping()
                {
                    Table("items");
                    Id<Guid>("_id");
                    Field<Doc>("_doc").AsJsonb(Holders.Doc);
                }
            }
            """;

        var (run, output) = RunSingle(source);

        await Assert.That(BlockingIds(run)).IsEmpty();
        await Assert.That(CompilerErrors(output)).IsEmpty();
        await Assert.That(Ids(run)).Contains("TORP0211");
        await AssertAllNonBlockingInfo(run, "TORP0211");

        var columns = ColumnsOf(run, "ItemMapping.Columns.g.cs");
        await Assert.That(columns).Contains("JsonColumn<global::Shop.Item, global::Shop.Doc>");
        await Assert.That(columns).DoesNotContain("public readonly ");
        await Assert.That(columns).DoesNotContain("JsonTextPath<");
    }

    [Test]
    public async Task ReportsNonBlockingTorp0212OnCyclesDepthLimitAndInstanceCap()
    {
        var wideBuilder = new StringBuilder();
        wideBuilder.AppendLine(
            "public sealed class WideLeaf { public string V { get; set; } = \"\"; }"
        );
        wideBuilder.AppendLine("public sealed class WideBranch {");

        for (var i = 0; i < 20; i++)
        {
            wideBuilder.AppendLine(
                CultureInfo.InvariantCulture,
                $"    public WideLeaf L{i} {{ get; set; }} = new();"
            );
        }

        wideBuilder.AppendLine("}");
        wideBuilder.AppendLine("public sealed class WideRoot {");

        for (var i = 0; i < 15; i++)
        {
            wideBuilder.AppendLine(
                CultureInfo.InvariantCulture,
                $"    public WideBranch B{i} {{ get; set; }} = new();"
            );
        }

        wideBuilder.AppendLine("}");

        var source = $$"""
            #pragma warning disable CS0169, CS0414, CS0649

            using System;
            using System.Text.Json.Serialization;
            using Torpor.Mapping;

            namespace Shop;

            public sealed class Node
            {
                public string Label { get; set; } = "";
                public Node? Parent { get; set; }
            }

            public sealed class D0 { public D1 N { get; set; } = new(); }
            public sealed class D1 { public D2 N { get; set; } = new(); }
            public sealed class D2 { public D3 N { get; set; } = new(); }
            public sealed class D3 { public D4 N { get; set; } = new(); }
            public sealed class D4 { public D5 N { get; set; } = new(); }
            public sealed class D5 { public D6 N { get; set; } = new(); }
            public sealed class D6 { public D7 N { get; set; } = new(); }
            public sealed class D7 { public D8 N { get; set; } = new(); }
            public sealed class D8 { public D9 N { get; set; } = new(); }
            public sealed class D9 { public string Leaf { get; set; } = ""; }

            {{wideBuilder}}

            public sealed class Item
            {
                private Guid _id;
                private Node _tree = new();
                private D0 _deep = new();
                private WideRoot _wide = new();
            }

            [JsonSerializable(typeof(Node))]
            [JsonSerializable(typeof(D0))]
            [JsonSerializable(typeof(WideRoot))]
            public sealed partial class Ctx : JsonSerializerContext;

            public sealed class ItemMapping : ClassMapping<Item>
            {
                public ItemMapping()
                {
                    Table("items");
                    Id<Guid>("_id");
                    Field<Node>("_tree").AsJsonb(Ctx.Default.Node);
                    Field<D0>("_deep").AsJsonb(Ctx.Default.D0);
                    Field<WideRoot>("_wide").AsJsonb(Ctx.Default.WideRoot);
                }
            }
            """;

        var (run, output) = RunSingle(
            source,
            ContextStub("Shop", "Ctx", ("Node", "Node"), ("D0", "D0"), ("WideRoot", "WideRoot"))
        );

        await Assert.That(BlockingIds(run)).IsEmpty();
        await Assert.That(CompilerErrors(output)).IsEmpty();
        await Assert.That(Ids(run).Count(id => id == "TORP0212")).IsGreaterThanOrEqualTo(3);
        await AssertAllNonBlockingInfo(run, "TORP0212");

        var messages = string.Join(
            "\n",
            run.Diagnostics.Where(d => d.Id == "TORP0212")
                .Select(d => d.GetMessage(CultureInfo.InvariantCulture))
        );
        await Assert.That(messages).Contains("cycle");
        await Assert.That(messages).Contains("depth");
        await Assert.That(messages).Contains("256");
    }

    [Test]
    public async Task ReportsBlockingTorp0213ForInvalidJsonAttributeArguments()
    {
        const string source = """
            #pragma warning disable CS0169, CS0414, CS0649

            using System;
            using System.Text.Json.Serialization;
            using Torpor.Mapping;

            namespace Shop;

            public sealed class Doc
            {
                [JsonPropertyName("bad\0name")]
                public string A { get; set; } = "";
            }

            public sealed class Item { private Guid _id; private Doc _doc = new(); }

            [JsonSourceGenerationOptions(PropertyNamingPolicy = (JsonKnownNamingPolicy)99)]
            [JsonSerializable(typeof(Doc))]
            public sealed partial class BadCtx : JsonSerializerContext;

            public sealed class ItemMapping : ClassMapping<Item>
            {
                public ItemMapping()
                {
                    Table("items");
                    Id<Guid>("_id");
                    Field<Doc>("_doc").AsJsonb(BadCtx.Default.Doc);
                }
            }
            """;

        var (run, _) = RunSingle(source, ContextStub("Shop", "BadCtx", ("Doc", "Doc")));

        await Assert.That(Ids(run).Count(id => id == "TORP0213")).IsEqualTo(2);
        await Assert
            .That(
                run.Diagnostics.Where(d => d.Id == "TORP0213")
                    .All(d => d.Severity == DiagnosticSeverity.Error)
            )
            .IsTrue();
    }

    [Test]
    public async Task ReportsBlockingTorp0214OnReservedNestedMemberNamesAndEnclosingClassName()
    {
        const string source = """
            #pragma warning disable CS0169, CS0414, CS0649

            using System;
            using System.Text.Json.Serialization;
            using Torpor.Mapping;

            namespace Shop;

            public sealed class Doc
            {
                public string Contains { get; set; } = "";
                public string Of { get; set; } = "";
                public string Generated { get; set; } = "";
                public string ToString { get; set; } = "";
                public string Doc_Shop_DocJsonColumn { get; set; } = "";
            }

            public sealed class Item { private Guid _id; private Doc _doc = new(); }

            [JsonSerializable(typeof(Doc))]
            public sealed partial class Ctx : JsonSerializerContext;

            public sealed class ItemMapping : ClassMapping<Item>
            {
                public ItemMapping()
                {
                    Table("items");
                    Id<Guid>("_id");
                    Field<Doc>("_doc").AsJsonb(Ctx.Default.Doc);
                }
            }
            """;

        var (run, _) = RunSingle(source, ContextStub("Shop", "Ctx", ("Doc", "Doc")));

        await Assert.That(Ids(run).Count(id => id == "TORP0214")).IsEqualTo(5);
    }

    [Test]
    public async Task ReportsBlockingTorp0215OnDuplicateWireNamesAndEnumMemberNames()
    {
        const string source = """
            #pragma warning disable CS0169, CS0414, CS0649

            using System;
            using System.Text.Json.Serialization;
            using Torpor.Mapping;

            namespace Shop;

            public enum DupEnum
            {
                [JsonStringEnumMemberName("same")]
                One,
                [JsonStringEnumMemberName("same")]
                Two,
            }

            public class BaseDoc { public string Name { get; set; } = ""; }
            public sealed class Doc : BaseDoc
            {
                public new string Name { get; set; } = "";
                [JsonConverter(typeof(JsonStringEnumConverter<DupEnum>))]
                public DupEnum Kind { get; set; }
            }

            public sealed class Item { private Guid _id; private Doc _doc = new(); }

            [JsonSerializable(typeof(Doc))]
            public sealed partial class Ctx : JsonSerializerContext;

            public sealed class ItemMapping : ClassMapping<Item>
            {
                public ItemMapping()
                {
                    Table("items");
                    Id<Guid>("_id");
                    Field<Doc>("_doc").AsJsonb(Ctx.Default.Doc);
                }
            }
            """;

        var (run, _) = RunSingle(source, ContextStub("Shop", "Ctx", ("Doc", "Doc")));

        await Assert.That(Ids(run).Count(id => id == "TORP0215")).IsGreaterThanOrEqualTo(2);
    }

    [Test]
    public async Task ReportsNonBlockingTorp0216Torp0217Torp0218Torp0219()
    {
        const string source = """
            #pragma warning disable CS0169, CS0414, CS0649

            using System;
            using System.Collections.Generic;
            using System.Text.Json;
            using System.Text.Json.Nodes;
            using System.Text.Json.Serialization;
            using Torpor.Mapping;

            namespace Shop;

            [Flags]
            public enum MyFlags { None = 0, Read = 1, Write = 2 }
            public enum ULongEnum : ulong { A = 1 }
            public enum PlainEnum { A, B }
            public sealed class DynamicEnumConverter : JsonStringEnumConverter<PlainEnum>
            {
                public DynamicEnumConverter() : base(JsonNamingPolicy.CamelCase) { }
            }

            [JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
            [JsonDerivedType(typeof(SubDoc), "sub")]
            public class PolyDoc
            {
                public string BaseName { get; set; } = "";
                [JsonExtensionData]
                public Dictionary<string, JsonElement>? Extra { get; set; }
            }

            public sealed class SubDoc : PolyDoc { public int SubOnly { get; set; } }

            public sealed class Doc
            {
                [JsonConverter(typeof(JsonStringEnumConverter<MyFlags>))]
                public MyFlags Flags { get; set; }
                [JsonConverter(typeof(DynamicEnumConverter))]
                public PlainEnum DynEnum { get; set; }
                public ULongEnum BigEnum { get; set; }
                public TimeSpan Duration { get; set; }
                public ulong Big { get; set; }
                public Uri? Link { get; set; }
                public JsonElement Raw { get; set; }
                public JsonNode? Node { get; set; }
                public byte[] Bytes { get; set; } = [];
                public Half HalfVal { get; set; }
                public Int128 I128 { get; set; }
                public UInt128 U128 { get; set; }
                public Dictionary<int, string> IntMap { get; set; } = new();
                [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
                public int Attempts { get; set; }
                [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
                public int? MaybeAttempts { get; set; }
                public PolyDoc Poly { get; set; } = new();
                public string Kept { get; set; } = "";
            }

            public sealed class Item { private Guid _id; private Doc _doc = new(); }

            [JsonSerializable(typeof(Doc))]
            public sealed partial class Ctx : JsonSerializerContext;

            public sealed class ItemMapping : ClassMapping<Item>
            {
                public ItemMapping()
                {
                    Table("items");
                    Id<Guid>("_id");
                    Field<Doc>("_doc").AsJsonb(Ctx.Default.Doc);
                }
            }
            """;

        var (run, output) = RunSingle(source, ContextStub("Shop", "Ctx", ("Doc", "Doc")));

        await Assert.That(BlockingIds(run)).IsEmpty();
        await Assert.That(CompilerErrors(output)).IsEmpty();
        await AssertAllNonBlockingInfo(run, "TORP0216");
        await AssertAllNonBlockingInfo(run, "TORP0217");
        await AssertAllNonBlockingInfo(run, "TORP0218");
        await AssertAllNonBlockingInfo(run, "TORP0219");
        await Assert.That(Ids(run).Count(id => id == "TORP0216")).IsEqualTo(2);
        await Assert.That(Ids(run).Count(id => id == "TORP0219")).IsEqualTo(1);
    }

    [Test]
    public async Task InternalNestedEnumDowngradesColumnsClassToInternal()
    {
        const string source = """
            #pragma warning disable CS0169, CS0414, CS0649

            using System;
            using System.Text.Json.Serialization;
            using Torpor.Mapping;

            namespace Shop;

            internal enum SecretStatus { Open, Closed }
            internal sealed class SecretDoc { public SecretStatus Status { get; set; } }
            public sealed class Item { private Guid _id; private SecretDoc _doc = new(); }

            [JsonSerializable(typeof(SecretDoc))]
            internal sealed partial class Ctx : JsonSerializerContext;

            public sealed class ItemMapping : ClassMapping<Item>
            {
                public ItemMapping()
                {
                    Table("items");
                    Id<Guid>("_id");
                    Field<SecretDoc>("_doc").AsJsonb(Ctx.Default.SecretDoc);
                }
            }
            """;

        var (run, output) = RunSingle(
            source,
            ContextStub("Shop", "Ctx", isInternal: true, ("SecretDoc", "SecretDoc"))
        );

        await Assert.That(BlockingIds(run)).IsEmpty();
        await Assert.That(CompilerErrors(output)).IsEmpty();
        await Assert
            .That(ColumnsOf(run, "ItemMapping.Columns.g.cs"))
            .Contains("internal static class ItemColumns");
    }

    [Test]
    public async Task SignatureQueryOnJsonbColumnReportsTorp0082NamingJsonbAndColumns()
    {
        const string source = """
            #pragma warning disable CS0169, CS0414, CS0649

            using System;
            using System.Text.Json.Serialization;
            using Torpor.Contexts;
            using Torpor.Mapping;

            namespace Shop;

            public sealed class Payload { public string Tier { get; set; } = ""; }
            public sealed class Ticket
            {
                private Guid _id;
                private Payload _payload = new();
            }

            [JsonSerializable(typeof(Payload))]
            public sealed partial class TicketJsonContext : JsonSerializerContext;

            public sealed class TicketMapping : ClassMapping<Ticket>
            {
                public TicketMapping()
                {
                    Table("tickets");
                    Id<Guid>("_id");
                    Field<Payload>("_payload").AsJsonb(TicketJsonContext.Default.Payload);
                }
            }

            [Aggregate(typeof(Ticket))]
            public sealed partial class SupportSession
            {
                public sealed partial class TicketRepository
                {
                    public partial System.Threading.Tasks.ValueTask<long> CountBy(Payload payload);
                }
            }
            """;

        var (run, _) = RunSingle(
            source,
            ContextStub("Shop", "TicketJsonContext", ("Payload", "Payload"))
        );

        var torp0082 = run.Diagnostics.Where(d => d.Id == "TORP0082").ToList();
        var summary = string.Join(
            " | ",
            run.Diagnostics.Select(d => $"{d.Id}: {d.GetMessage(CultureInfo.InvariantCulture)}")
        );

        await Assert.That(torp0082).Count().IsEqualTo(1).Because(summary);
        var message = torp0082[0].GetMessage(CultureInfo.InvariantCulture);
        await Assert.That(message).Contains("jsonb");
        await Assert.That(message).Contains("TicketColumns");
    }

    [Test]
    public async Task HalfTypedAttributesAndErrorTypesNeverCrashGenerator()
    {
        const string source = """
            #pragma warning disable CS0169, CS0414, CS0649

            using System;
            using System.Text.Json.Serialization;
            using Torpor.Mapping;

            namespace Shop;

            public sealed class BrokenDoc
            {
                [JsonPropertyName(UnknownConst)]
                public string A { get; set; } = "";
                public MissingType B { get; set; }
            }

            public sealed class Item { private Guid _id; private BrokenDoc _doc = new(); }

            [JsonSourceGenerationOptions(PropertyNamingPolicy = UnknownPolicy)]
            [JsonSerializable(typeof(BrokenDoc))]
            public sealed partial class Ctx : JsonSerializerContext;

            public sealed class ItemMapping : ClassMapping<Item>
            {
                public ItemMapping()
                {
                    Table("items");
                    Id<Guid>("_id");
                    Field<BrokenDoc>("_doc").AsJsonb(Ctx.Default.BrokenDoc);
                }
            }
            """;

        var (run, _) = RunSingle(source);

        await Assert.That(Ids(run)).DoesNotContain("CS8785");
    }

    [Test]
    public async Task UnrelatedEditReusesCachedColumnsOutput()
    {
        const string source = """
            #pragma warning disable CS0169, CS0414, CS0649

            using System;
            using System.Text.Json.Serialization;
            using Torpor.Mapping;

            namespace Shop;

            public sealed class Doc { public string Tier { get; set; } = ""; }
            public sealed class Item { private Guid _id; private Doc _doc = new(); }

            [JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
            [JsonSerializable(typeof(Doc))]
            public sealed partial class Ctx : JsonSerializerContext;

            public sealed class ItemMapping : ClassMapping<Item>
            {
                public ItemMapping()
                {
                    Table("items");
                    Id<Guid>("_id");
                    Field<Doc>("_doc").AsJsonb(Ctx.Default.Doc);
                }
            }
            """;

        var compilation = GeneratorHarness.Compilation([
            source,
            ContextStub("Shop", "Ctx", ("Doc", "Doc")),
        ]);
        var driver = GeneratorHarness.Driver().RunGenerators(compilation);
        var updated = compilation.AddSyntaxTrees(
            CSharpSyntaxTree.ParseText(
                "namespace Unrelated { internal sealed class Marker { } }",
                (CSharpParseOptions)compilation.SyntaxTrees.First().Options
            )
        );
        var rerun = driver.RunGenerators(updated).GetRunResult();
        var result = rerun.Results.Single();

        var readOutputs = result
            .TrackedSteps[MappingPipeline.ReadStep]
            .SelectMany(step => step.Outputs)
            .ToList();

        var resolveOutputs = result
            .TrackedSteps[MappingPipeline.ResolveStep]
            .SelectMany(step => step.Outputs)
            .ToList();

        var outputSteps = result
            .TrackedOutputSteps.Values.SelectMany(steps => steps)
            .SelectMany(step => step.Outputs)
            .ToList();

        await Assert.That(readOutputs).IsNotEmpty();
        await Assert.That(resolveOutputs).IsNotEmpty();
        await Assert.That(outputSteps).IsNotEmpty();

        await Assert
            .That(
                readOutputs.All(o =>
                    o.Reason
                        is IncrementalStepRunReason.Cached
                            or IncrementalStepRunReason.Unchanged
                )
            )
            .IsTrue();

        await Assert
            .That(
                resolveOutputs.All(o =>
                    o.Reason
                        is IncrementalStepRunReason.Cached
                            or IncrementalStepRunReason.Unchanged
                )
            )
            .IsTrue();

        await Assert
            .That(
                outputSteps.All(o =>
                    o.Reason
                        is IncrementalStepRunReason.Cached
                            or IncrementalStepRunReason.Unchanged
                )
            )
            .IsTrue();
    }

    [Test]
    public async Task CyclicAndDeepDictionariesStopWithTorp0212AndCompileCleanly()
    {
        const string source = """
            #pragma warning disable CS0169, CS0414, CS0649

            using System;
            using System.Collections.Generic;
            using System.Text.Json.Serialization;
            using Torpor.Mapping;

            namespace Shop;

            public sealed class SelfDict : Dictionary<string, SelfDict>;

            public sealed class MutualA : Dictionary<string, MutualB>;
            public sealed class MutualB : Dictionary<string, MutualA>;

            public sealed class DeepDictDoc
            {
                public Dictionary<string, Dictionary<string, Dictionary<string, Dictionary<string, Dictionary<string, Dictionary<string, Dictionary<string, Dictionary<string, Dictionary<string, string>>>>>>>>> Deep { get; set; } = new();
            }

            public sealed class Item
            {
                private Guid _id;
                private SelfDict _self = new();
                private MutualA _mutual = new();
                private DeepDictDoc _deep = new();
            }

            [JsonSerializable(typeof(SelfDict))]
            [JsonSerializable(typeof(MutualA))]
            [JsonSerializable(typeof(DeepDictDoc))]
            public sealed partial class Ctx : JsonSerializerContext;

            public sealed class ItemMapping : ClassMapping<Item>
            {
                public ItemMapping()
                {
                    Table("items");
                    Id<Guid>("_id");
                    Field<SelfDict>("_self").AsJsonb(Ctx.Default.SelfDict);
                    Field<MutualA>("_mutual").AsJsonb(Ctx.Default.MutualA);
                    Field<DeepDictDoc>("_deep").AsJsonb(Ctx.Default.DeepDictDoc);
                }
            }
            """;

        var (run, output) = RunSingle(
            source,
            ContextStub(
                "Shop",
                "Ctx",
                ("SelfDict", "SelfDict"),
                ("MutualA", "MutualA"),
                ("DeepDictDoc", "DeepDictDoc")
            )
        );

        await Assert.That(BlockingIds(run)).IsEmpty();
        await Assert.That(CompilerErrors(output)).IsEmpty();
        await AssertAllNonBlockingInfo(run, "TORP0212");

        var messages = string.Join(
            "\n",
            run.Diagnostics.Where(d => d.Id == "TORP0212")
                .Select(d => d.GetMessage(CultureInfo.InvariantCulture))
        );

        await Assert.That(messages).Contains("SelfDict");
        await Assert.That(messages).Contains("MutualA");
        await Assert.That(messages).Contains("depth");

        var columns = ColumnsOf(run, "ItemMapping.Columns.g.cs");

        await Assert
            .That(columns)
            .Contains(
                "JsonDictionaryColumn<global::Shop.Item, global::Shop.SelfDict, global::Torpor.Sessions.Queries.Criteria.JsonObjectPath<global::Shop.Item>>"
            );
    }

    [Test]
    public async Task JsonSerializerDefaultsWebAppliesCamelCaseAllowsOverrideAndRejectsInvalid()
    {
        const string source = """
            #pragma warning disable CS0169, CS0414, CS0649

            using System;
            using System.Text.Json;
            using System.Text.Json.Serialization;
            using Torpor.Mapping;

            namespace Shop;

            public sealed class Doc { public string FirstName { get; set; } = ""; }
            public sealed class WebItem { private Guid _id; private Doc _doc = new(); }
            public sealed class WebUnspecifiedItem { private Guid _id; private Doc _doc = new(); }
            public sealed class OverrideItem { private Guid _id; private Doc _doc = new(); }
            public sealed class InvalidItem { private Guid _id; private Doc _doc = new(); }

            [JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
            [JsonSerializable(typeof(Doc))]
            public sealed partial class WebCtx : JsonSerializerContext;

            [JsonSourceGenerationOptions(
                JsonSerializerDefaults.Web,
                PropertyNamingPolicy = JsonKnownNamingPolicy.Unspecified
            )]
            [JsonSerializable(typeof(Doc))]
            public sealed partial class WebUnspecifiedCtx : JsonSerializerContext;

            [JsonSourceGenerationOptions(
                JsonSerializerDefaults.Web,
                PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower
            )]
            [JsonSerializable(typeof(Doc))]
            public sealed partial class OverrideCtx : JsonSerializerContext;

            [JsonSourceGenerationOptions((JsonSerializerDefaults)99)]
            [JsonSerializable(typeof(Doc))]
            public sealed partial class InvalidCtx : JsonSerializerContext;

            public sealed class WebItemMapping : ClassMapping<WebItem>
            {
                public WebItemMapping()
                {
                    Table("web_items");
                    Id<Guid>("_id");
                    Field<Doc>("_doc").AsJsonb(WebCtx.Default.Doc);
                }
            }

            public sealed class WebUnspecifiedItemMapping : ClassMapping<WebUnspecifiedItem>
            {
                public WebUnspecifiedItemMapping()
                {
                    Table("web_unspecified_items");
                    Id<Guid>("_id");
                    Field<Doc>("_doc").AsJsonb(WebUnspecifiedCtx.Default.Doc);
                }
            }

            public sealed class OverrideItemMapping : ClassMapping<OverrideItem>
            {
                public OverrideItemMapping()
                {
                    Table("override_items");
                    Id<Guid>("_id");
                    Field<Doc>("_doc").AsJsonb(OverrideCtx.Default.Doc);
                }
            }

            public sealed class InvalidItemMapping : ClassMapping<InvalidItem>
            {
                public InvalidItemMapping()
                {
                    Table("invalid_items");
                    Id<Guid>("_id");
                    Field<Doc>("_doc").AsJsonb(InvalidCtx.Default.Doc);
                }
            }
            """;

        var (run, _) = RunSingle(
            source,
            ContextStub("Shop", "WebCtx", ("Doc", "Doc")),
            ContextStub("Shop", "WebUnspecifiedCtx", ("Doc", "Doc")),
            ContextStub("Shop", "OverrideCtx", ("Doc", "Doc")),
            ContextStub("Shop", "InvalidCtx", ("Doc", "Doc"))
        );

        await Assert
            .That(ColumnsOf(run, "WebItemMapping.Columns.g.cs"))
            .Contains("[\"firstName\"]");
        await Assert
            .That(ColumnsOf(run, "WebUnspecifiedItemMapping.Columns.g.cs"))
            .Contains("[\"firstName\"]");
        await Assert
            .That(ColumnsOf(run, "OverrideItemMapping.Columns.g.cs"))
            .Contains("[\"first_name\"]");
        await Assert.That(Ids(run).Count(id => id == "TORP0213")).IsEqualTo(1);
    }

    [Test]
    public async Task ConstructorParameterAndUnderscoreMemberNamesCompileAndReservedDoubleUnderscoreReportsTorp0214()
    {
        const string validSource = """
            #pragma warning disable CS0169, CS0414, CS0649

            using System;
            using System.Text.Json.Serialization;
            using Torpor.Mapping;

            namespace Shop;

            public sealed class Nested
            {
                public string path { get; set; } = "";
                public string shape { get; set; } = "";
                public string ordinal { get; set; } = "";
                public string typeInfo { get; set; } = "";
                public string _column { get; set; } = "";
                public string _path { get; set; } = "";
            }

            public sealed class Doc
            {
                public string path { get; set; } = "";
                public string shape { get; set; } = "";
                public string ordinal { get; set; } = "";
                public string typeInfo { get; set; } = "";
                public string _column { get; set; } = "";
                public string _path { get; set; } = "";
                public string Payload_Shop_DocJsonColumn_2 { get; set; } = "";
                public Nested Child { get; set; } = new();
            }

            public sealed class Item
            {
                private Guid _id;
                private Doc _payload = new();
                private string _payload_Shop_DocJsonColumn = "";
            }

            [JsonSerializable(typeof(Doc))]
            public sealed partial class Ctx : JsonSerializerContext;

            public sealed class ItemMapping : ClassMapping<Item>
            {
                public ItemMapping()
                {
                    Table("items");
                    Id<Guid>("_id");
                    Field<Doc>("_payload").AsJsonb(Ctx.Default.Doc);
                    Field<string>("_payload_Shop_DocJsonColumn");
                }
            }
            """;

        var (validRun, validOutput) = RunSingle(
            validSource,
            ContextStub("Shop", "Ctx", ("Doc", "Doc"))
        );

        await Assert.That(BlockingIds(validRun)).IsEmpty();
        await Assert.That(CompilerErrors(validOutput)).IsEmpty();

        var columns = ColumnsOf(validRun, "ItemMapping.Columns.g.cs");

        await Assert.That(columns).Contains("public sealed class Payload_Shop_DocJsonColumn_3");

        const string invalidSource = """
            #pragma warning disable CS0169, CS0414, CS0649

            using System;
            using System.Text.Json.Serialization;
            using Torpor.Mapping;

            namespace Shop;

            public sealed class BadDoc
            {
                public string __column { get; set; } = "";
                public string __path { get; set; } = "";
            }

            public sealed class Item { private Guid _id; private BadDoc _doc = new(); }

            [JsonSerializable(typeof(BadDoc))]
            public sealed partial class Ctx : JsonSerializerContext;

            public sealed class ItemMapping : ClassMapping<Item>
            {
                public ItemMapping()
                {
                    Table("items");
                    Id<Guid>("_id");
                    Field<BadDoc>("_doc").AsJsonb(Ctx.Default.BadDoc);
                }
            }
            """;

        var (invalidRun, _) = RunSingle(
            invalidSource,
            ContextStub("Shop", "Ctx", ("BadDoc", "BadDoc"))
        );

        await Assert.That(Ids(invalidRun).Count(id => id == "TORP0214")).IsEqualTo(2);
    }

    [Test]
    public async Task NonObjectRootTypesAndVersionOrJsonDocumentEmitOpaqueWithTorp0218AndNoFakeMembers()
    {
        const string source = """
            #pragma warning disable CS0169, CS0414, CS0649

            using System;
            using System.Text.Json;
            using System.Text.Json.Nodes;
            using System.Text.Json.Serialization;
            using Torpor.Mapping;

            namespace Shop;

            public interface IDoc { string Name { get; } }

            public sealed class Holder
            {
                public Version? AppVersion { get; set; }
                public JsonDocument? RawDoc { get; set; }
                public string Label { get; set; } = "";
            }

            public sealed class Item
            {
                private Guid _id;
                private JsonElement _elem;
                private JsonDocument? _jdoc;
                private JsonNode? _node;
                private Uri? _uri;
                private Version? _ver;
                private IDoc? _iface;
                private Holder _holder = new();
            }

            [JsonSerializable(typeof(JsonElement))]
            [JsonSerializable(typeof(JsonDocument))]
            [JsonSerializable(typeof(JsonNode))]
            [JsonSerializable(typeof(Uri))]
            [JsonSerializable(typeof(Version))]
            [JsonSerializable(typeof(IDoc))]
            [JsonSerializable(typeof(Holder))]
            public sealed partial class Ctx : JsonSerializerContext;

            public sealed class ItemMapping : ClassMapping<Item>
            {
                public ItemMapping()
                {
                    Table("items");
                    Id<Guid>("_id");
                    Field<JsonElement>("_elem").AsJsonb(Ctx.Default.JsonElement);
                    Field<JsonDocument?>("_jdoc").AsJsonb(Ctx.Default.JsonDocument);
                    Field<JsonNode?>("_node").AsJsonb(Ctx.Default.JsonNode);
                    Field<Uri?>("_uri").AsJsonb(Ctx.Default.Uri);
                    Field<Version?>("_ver").AsJsonb(Ctx.Default.Version);
                    Field<IDoc?>("_iface").AsJsonb(Ctx.Default.IDoc);
                    Field<Holder>("_holder").AsJsonb(Ctx.Default.Holder);
                }
            }
            """;

        var (run, output) = RunSingle(
            source,
            ContextStub(
                "Shop",
                "Ctx",
                ("JsonElement", "JsonElement"),
                ("JsonDocument", "JsonDocument"),
                ("System.Text.Json.Nodes.JsonNode", "JsonNode"),
                ("Uri", "Uri"),
                ("Version", "Version"),
                ("IDoc", "IDoc"),
                ("Holder", "Holder")
            )
        );

        await Assert.That(BlockingIds(run)).IsEmpty();
        await Assert.That(CompilerErrors(output)).IsEmpty();
        await AssertAllNonBlockingInfo(run, "TORP0218");
        await Assert.That(Ids(run).Count(id => id == "TORP0218")).IsEqualTo(8);

        var columns = ColumnsOf(run, "ItemMapping.Columns.g.cs");

        await Assert.That(columns).DoesNotContain("ValueKind");
        await Assert.That(columns).DoesNotContain("Major");
        await Assert.That(columns).DoesNotContain("Scheme");
        await Assert.That(columns).DoesNotContain("RootElement");
        await Assert.That(columns).DoesNotContain("Options");
        await Assert.That(columns).DoesNotContain("AppVersion");
        await Assert.That(columns).DoesNotContain("RawDoc");
        await Assert.That(columns).Contains("Label");
    }

    [Test]
    public async Task CustomJsonConverterAttributeSubclassAndInvalidConverterArgAreHandled()
    {
        const string source = """
            #pragma warning disable CS0169, CS0414, CS0649

            using System;
            using System.Text.Json;
            using System.Text.Json.Serialization;
            using Torpor.Mapping;

            namespace Shop;

            public sealed class CustomAttr : JsonConverterAttribute
            {
                public override JsonConverter? CreateConverter(Type typeToConvert) => null;
            }

            [CustomAttr]
            public sealed class ConvertedRoot { public string Secret { get; set; } = ""; }

            public sealed class Box { public string Inner { get; set; } = ""; }

            public sealed class Doc
            {
                [CustomAttr]
                public Box CustomBox { get; set; } = new();
                public string Kept { get; set; } = "";
            }

            public sealed class Item
            {
                private Guid _id;
                private ConvertedRoot _root = new();
                private Doc _doc = new();
            }

            [JsonSerializable(typeof(ConvertedRoot))]
            [JsonSerializable(typeof(Doc))]
            public sealed partial class Ctx : JsonSerializerContext;

            public sealed class ItemMapping : ClassMapping<Item>
            {
                public ItemMapping()
                {
                    Table("items");
                    Id<Guid>("_id");
                    Field<ConvertedRoot>("_root").AsJsonb(Ctx.Default.ConvertedRoot);
                    Field<Doc>("_doc").AsJsonb(Ctx.Default.Doc);
                }
            }
            """;

        var (run, output) = RunSingle(
            source,
            ContextStub("Shop", "Ctx", ("ConvertedRoot", "ConvertedRoot"), ("Doc", "Doc"))
        );

        await Assert.That(BlockingIds(run)).IsEmpty();
        await Assert.That(CompilerErrors(output)).IsEmpty();
        await AssertAllNonBlockingInfo(run, "TORP0210");
        await Assert.That(Ids(run).Count(id => id == "TORP0210")).IsEqualTo(2);

        var columns = ColumnsOf(run, "ItemMapping.Columns.g.cs");

        await Assert.That(columns).DoesNotContain("Secret");
        await Assert.That(columns).DoesNotContain("CustomBox");
        await Assert.That(columns).Contains("Kept");

        const string brokenConverterSource = """
            #pragma warning disable CS0169, CS0414, CS0649

            using System;
            using System.Text.Json.Serialization;
            using Torpor.Mapping;

            namespace Shop;

            public sealed class BrokenDoc
            {
                [JsonConverter(typeof(MissingConverterType))]
                public string Bad { get; set; } = "";
            }

            public sealed class Item { private Guid _id; private BrokenDoc _doc = new(); }

            [JsonSerializable(typeof(BrokenDoc))]
            public sealed partial class Ctx : JsonSerializerContext;

            public sealed class ItemMapping : ClassMapping<Item>
            {
                public ItemMapping()
                {
                    Table("items");
                    Id<Guid>("_id");
                    Field<BrokenDoc>("_doc").AsJsonb(Ctx.Default.BrokenDoc);
                }
            }
            """;

        var (brokenRun, _) = RunSingle(
            brokenConverterSource,
            ContextStub("Shop", "Ctx", ("BrokenDoc", "BrokenDoc"))
        );

        await Assert.That(Ids(brokenRun)).DoesNotContain("CS8785");
        await Assert.That(Ids(brokenRun)).Contains("TORP0213");
    }

    [Test]
    public async Task InheritedJsonAttributesOnOverriddenPropertiesArePreserved()
    {
        const string source = """
            #pragma warning disable CS0169, CS0414, CS0649

            using System;
            using System.Text.Json;
            using System.Text.Json.Serialization;
            using Torpor.Mapping;

            namespace Shop;

            public sealed class CustomBox { public int X { get; set; } }
            public sealed class CustomBoxConverter : JsonConverter<CustomBox>
            {
                public override CustomBox Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) => new();
                public override void Write(Utf8JsonWriter w, CustomBox v, JsonSerializerOptions o) { }
            }

            public class BaseDoc
            {
                [JsonPropertyName("wire_title")]
                public virtual string Title { get; set; } = "";

                [JsonIgnore]
                public virtual string Hidden { get; set; } = "";

                [JsonConverter(typeof(CustomBoxConverter))]
                public virtual CustomBox Box { get; set; } = new();
            }

            public sealed class DerivedDoc : BaseDoc
            {
                public override string Title { get; set; } = "";
                public override string Hidden { get; set; } = "";
                public override CustomBox Box { get; set; } = new();
            }

            public sealed class Item { private Guid _id; private DerivedDoc _doc = new(); }

            [JsonSerializable(typeof(DerivedDoc))]
            public sealed partial class Ctx : JsonSerializerContext;

            public sealed class ItemMapping : ClassMapping<Item>
            {
                public ItemMapping()
                {
                    Table("items");
                    Id<Guid>("_id");
                    Field<DerivedDoc>("_doc").AsJsonb(Ctx.Default.DerivedDoc);
                }
            }
            """;

        var (run, output) = RunSingle(
            source,
            ContextStub("Shop", "Ctx", ("DerivedDoc", "DerivedDoc"))
        );

        await Assert.That(BlockingIds(run)).IsEmpty();
        await Assert.That(CompilerErrors(output)).IsEmpty();
        await AssertAllNonBlockingInfo(run, "TORP0210");

        var columns = ColumnsOf(run, "ItemMapping.Columns.g.cs");

        await Assert.That(columns).Contains("[\"wire_title\"]");
        await Assert.That(columns).DoesNotContain("Hidden");
        await Assert.That(columns).DoesNotContain("Box");
    }

    [Test]
    public async Task IgnoreReadOnlyPropertiesAndFieldsAreHonored()
    {
        const string source = """
            #pragma warning disable CS0169, CS0414, CS0649

            using System;
            using System.Text.Json.Serialization;
            using Torpor.Mapping;

            namespace Shop;

            public class BaseDoc
            {
                public virtual string InheritedSetter { get; set; } = "";
                public virtual string InheritedGetter { get; set; } = "";
            }

            public sealed class Doc : BaseDoc
            {
                public override string InheritedSetter { get => base.InheritedSetter; }
                public override string InheritedGetter { set => base.InheritedGetter = value; }
                public string Writable { get; set; } = "";
                public string InitOnly { get; init; } = "";
                public string Computed => Writable;
                public string NonPublicSetter { get; private set; } = "";
                [JsonInclude]
                public string IncludedPrivateSetter { get; private set; } = "";
                public string MutableField = "";
                public readonly string ReadOnlyField = "";
            }

            public sealed class Item { private Guid _id; private Doc _doc = new(); }

            [JsonSourceGenerationOptions(
                IncludeFields = true,
                IgnoreReadOnlyProperties = true,
                IgnoreReadOnlyFields = true
            )]
            [JsonSerializable(typeof(Doc))]
            public sealed partial class Ctx : JsonSerializerContext;

            public sealed class ItemMapping : ClassMapping<Item>
            {
                public ItemMapping()
                {
                    Table("items");
                    Id<Guid>("_id");
                    Field<Doc>("_doc").AsJsonb(Ctx.Default.Doc);
                }
            }
            """;

        var (run, output) = RunSingle(source, ContextStub("Shop", "Ctx", ("Doc", "Doc")));

        await Assert.That(BlockingIds(run)).IsEmpty();
        await Assert.That(CompilerErrors(output)).IsEmpty();

        var columns = ColumnsOf(run, "ItemMapping.Columns.g.cs");

        await Assert.That(columns).Contains("InheritedSetter");
        await Assert.That(columns).Contains("InheritedGetter");
        await Assert.That(columns).Contains("Writable");
        await Assert.That(columns).Contains("InitOnly");
        await Assert.That(columns).Contains("IncludedPrivateSetter");
        await Assert.That(columns).Contains("MutableField");
        await Assert.That(columns).DoesNotContain("Computed");
        await Assert.That(columns).DoesNotContain("NonPublicSetter");
        await Assert.That(columns).DoesNotContain("ReadOnlyField");
    }

    [Test]
    public async Task UninferableStringDictionariesEmitJsonObjectColumnAndJsonObjectPath()
    {
        const string source = """
            #pragma warning disable CS0169, CS0414, CS0649

            using System;
            using System.Collections.Generic;
            using System.Text.Json;
            using System.Text.Json.Serialization;
            using Torpor.Mapping;

            namespace Shop;

            public sealed class Doc
            {
                public Dictionary<string, object> AnyMap { get; set; } = new();
                public Dictionary<string, JsonElement> RawMap { get; set; } = new();
            }

            public sealed class Item
            {
                private Guid _id;
                private Dictionary<string, object> _rootObj = new();
                private Dictionary<string, JsonElement> _rootElem = new();
                private Doc _doc = new();
            }

            [JsonSerializable(typeof(Dictionary<string, object>))]
            [JsonSerializable(typeof(Dictionary<string, JsonElement>))]
            [JsonSerializable(typeof(Doc))]
            public sealed partial class Ctx : JsonSerializerContext;

            public sealed class ItemMapping : ClassMapping<Item>
            {
                public ItemMapping()
                {
                    Table("items");
                    Id<Guid>("_id");
                    Field<Dictionary<string, object>>("_rootObj").AsJsonb(Ctx.Default.RootObj);
                    Field<Dictionary<string, JsonElement>>("_rootElem").AsJsonb(Ctx.Default.RootElem);
                    Field<Doc>("_doc").AsJsonb(Ctx.Default.Doc);
                }
            }
            """;

        var (run, output) = RunSingle(
            source,
            ContextStub(
                "Shop",
                "Ctx",
                ("Dictionary<string, object>", "RootObj"),
                ("Dictionary<string, JsonElement>", "RootElem"),
                ("Doc", "Doc")
            )
        );

        await Assert.That(BlockingIds(run)).IsEmpty();
        await Assert.That(CompilerErrors(output)).IsEmpty();

        var columns = ColumnsOf(run, "ItemMapping.Columns.g.cs");

        await Assert
            .That(columns)
            .Contains(
                "JsonObjectColumn<global::Shop.Item, global::System.Collections.Generic.Dictionary<string, object>> RootObj"
            );

        await Assert
            .That(columns)
            .Contains(
                "JsonObjectColumn<global::Shop.Item, global::System.Collections.Generic.Dictionary<string, global::System.Text.Json.JsonElement>> RootElem"
            );

        await Assert
            .That(columns)
            .Contains(
                "public readonly global::Torpor.Sessions.Queries.Criteria.JsonObjectPath<global::Shop.Item> AnyMap;"
            );

        await Assert
            .That(columns)
            .Contains(
                "public readonly global::Torpor.Sessions.Queries.Criteria.JsonObjectPath<global::Shop.Item> RawMap;"
            );
    }

    [Test]
    public async Task ShadowedMemberDuplicateWireNameReportsContainingTypes()
    {
        const string source = """
            #pragma warning disable CS0169, CS0414, CS0649

            using System;
            using System.Text.Json.Serialization;
            using Torpor.Mapping;

            namespace Shop;

            public class BaseDoc { public string Name { get; set; } = ""; }
            public sealed class Doc : BaseDoc { public new string Name { get; set; } = ""; }
            public sealed class Item { private Guid _id; private Doc _doc = new(); }

            [JsonSerializable(typeof(Doc))]
            public sealed partial class Ctx : JsonSerializerContext;

            public sealed class ItemMapping : ClassMapping<Item>
            {
                public ItemMapping()
                {
                    Table("items");
                    Id<Guid>("_id");
                    Field<Doc>("_doc").AsJsonb(Ctx.Default.Doc);
                }
            }
            """;

        var (run, _) = RunSingle(source, ContextStub("Shop", "Ctx", ("Doc", "Doc")));

        var message = run
            .Diagnostics.Single(d => d.Id == "TORP0215")
            .GetMessage(CultureInfo.InvariantCulture);

        await Assert.That(message).Contains("between Shop.Doc.Name and Shop.BaseDoc.Name");
    }

    [Test]
    public async Task OutOfRangeIgnoreConditionAndMismatchedStringEnumConverterReportExpectedDiagnostics()
    {
        const string source = """
            #pragma warning disable CS0169, CS0414, CS0649

            using System;
            using System.Text.Json.Serialization;
            using Torpor.Mapping;

            namespace Shop;

            public enum Color { Red, Blue }
            public enum Shape { Circle, Square }

            public sealed class Doc
            {
                [JsonIgnore(Condition = (JsonIgnoreCondition)99)]
                public string BadIgnore { get; set; } = "";

                [JsonConverter(typeof(JsonStringEnumConverter<Shape>))]
                public Color Mismatched { get; set; }
            }

            public sealed class Item { private Guid _id; private Doc _doc = new(); }

            [JsonSourceGenerationOptions(DefaultIgnoreCondition = (JsonIgnoreCondition)99)]
            [JsonSerializable(typeof(Doc))]
            public sealed partial class Ctx : JsonSerializerContext;

            public sealed class ItemMapping : ClassMapping<Item>
            {
                public ItemMapping()
                {
                    Table("items");
                    Id<Guid>("_id");
                    Field<Doc>("_doc").AsJsonb(Ctx.Default.Doc);
                }
            }
            """;

        var (run, _) = RunSingle(source, ContextStub("Shop", "Ctx", ("Doc", "Doc")));

        await Assert.That(Ids(run).Count(id => id == "TORP0213")).IsEqualTo(2);
        await AssertAllNonBlockingInfo(run, "TORP0216");
        await Assert.That(Ids(run).Count(id => id == "TORP0216")).IsEqualTo(1);
    }

    private static async Task AssertAllNonBlockingInfo(GeneratorDriverRunResult run, string id)
    {
        var matches = run.Diagnostics.Where(d => d.Id == id).ToList();

        await Assert.That(matches).IsNotEmpty();
        await Assert
            .That(matches.All(d => d.Severity == DiagnosticSeverity.Info))
            .IsTrue()
            .Because(id);
        await Assert
            .That(matches.All(d => d.Descriptor.CustomTags.Contains("NonBlocking")))
            .IsTrue()
            .Because(id);
    }

    private static string ContextStub(
        string ns,
        string contextName,
        params (string Type, string Property)[] members
    ) => ContextStub(ns, contextName, isInternal: false, members);

    private static string ContextStub(
        string ns,
        string contextName,
        bool isInternal,
        params (string Type, string Property)[] members
    )
    {
        var accessibility = isInternal ? "internal" : "public";
        var props = string.Join(
            "\n",
            members.Select(m =>
                $"    public JsonTypeInfo<{m.Type}> {m.Property} {{ get; }} = JsonTypeInfo.CreateJsonTypeInfo<{m.Type}>(new JsonSerializerOptions());"
            )
        );

        return $$"""
            using System;
            using System.Collections.Generic;
            using System.Text.Json;
            using System.Text.Json.Serialization.Metadata;

            namespace {{ns}};

            {{accessibility}} sealed partial class {{contextName}}
            {
                public static {{contextName}} Default { get; } = new();
                private {{contextName}}() : base(null) { }
            {{props}}
                protected override JsonSerializerOptions? GeneratedSerializerOptions => null;
                public override JsonTypeInfo? GetTypeInfo(Type type) => null;
            }
            """;
    }

    private static (GeneratorDriverRunResult Run, Compilation Output) RunSingle(
        params string[] sources
    )
    {
        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(
                GeneratorHarness.Compilation(sources),
                out var output,
                out _
            );

        return (driver.GetRunResult(), output);
    }

    private static string ColumnsOf(GeneratorDriverRunResult run, string suffix) =>
        run
            .GeneratedTrees.Single(tree => tree.FilePath.EndsWith(suffix, StringComparison.Ordinal))
            .ToString();

    private static int Count(string text, string value) =>
        text.Split(value, StringSplitOptions.None).Length - 1;

    private static List<string> Ids(GeneratorDriverRunResult run) =>
        [.. run.Diagnostics.Select(d => d.Id).Order(StringComparer.Ordinal)];

    private static List<string> BlockingIds(GeneratorDriverRunResult run) =>
        [
            .. run
                .Diagnostics.Where(d => !d.Descriptor.CustomTags.Contains("NonBlocking"))
                .Select(d => d.Id)
                .Order(StringComparer.Ordinal),
        ];

    private static List<string> CompilerErrors(Compilation output) =>
        [
            .. output
                .GetDiagnostics()
                .Where(d =>
                    d.Severity >= DiagnosticSeverity.Error
                    && !d.Id.StartsWith("TORP", StringComparison.Ordinal)
                )
                .Select(d => d.ToString()),
        ];
}
