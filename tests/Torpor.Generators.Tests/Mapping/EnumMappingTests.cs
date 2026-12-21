using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using TUnit.Assertions.Enums;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// Enum storage in the mapping DSL (ADR-0021): what the generator emits for each storage (the
/// converter, hydration, binding, the criteria descriptor, the registration and the DDL
/// definitions), and each refusal. A refused mapping still leaves generated code that compiles.
/// </summary>
public sealed class EnumMappingTests
{
    private const string Domain = """
        #pragma warning disable CS0169, CS0414, CS0649

        using System;

        namespace Shop
        {
            public enum OrderStatus { Draft, Placed, HTTPError }

            [Flags]
            public enum Permissions { None = 0, Read = 1, Write = 2, Admin = 4 }

            public enum Level : byte { Low = 1, High = 2 }

            public enum Big : long { A = 1, B = 5000000000 }

            public enum Huge : ulong { A = 1 }

            public enum Alias { Active = 1, Enabled = 1 }

            public enum Clash { FooBar, Foo_Bar }

            public enum Nothing { }

            [Flags]
            public enum NoFlags { }

            public enum Pair { First, Second }

            public enum LongLabel { ThisMemberNameIsDeliberatelyMuchLongerThanSixtyThreeBytesWhichPostgreSqlRefuses }

            public sealed class Order
            {
                private Guid _id;
                private OrderStatus _status;
                private OrderStatus? _previous;
                private Permissions _permissions;
                private Level _level;
                private Big _big;
                private Huge _huge;
                private Alias _alias;
                private Clash _clash;
                private LongLabel _label;
                private Nothing _nothing;
                private NoFlags _noFlags;
                private Pair _pairA;
                private Pair _pairB;
                private Shipping.Status _shipping;
                private Billing.Status _billing;
            }
        }

        namespace Shop.Billing
        {
            public enum Status { Open, Paid }
        }

        namespace Shop.Shipping
        {
            public enum Status { Packed, Sent }
        }
        """;

    private const string ConverterSource = """
        public sealed class OrderStatusConverter : IValueConverter<OrderStatus, string>
        {
            public static string ToProvider(OrderStatus value) => value.ToString();

            public static OrderStatus FromProvider(string value) => Enum.Parse<OrderStatus>(value);
        }
        """;

    private const string AllStorages = """
        Field<OrderStatus>("_status").AsString(EnumNaming.SnakeCase);
        Field<OrderStatus?>("_previous").AsNativeEnum("billing.order_status");
        Field<Permissions>("_permissions");
        Field<Level>("_level");
        Field<Big>("_big").AsInteger();
        """;

    [Test]
    public async Task EveryStorageGeneratesAConverterAndTheCodeCompiles()
    {
        var (run, output) = Run(AllStorages);

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();
        await Assert.That(Converters(run)).Count().IsEqualTo(5);
    }

    [Test]
    public async Task TextStorageSwitchesOverTheComputedNamesAndNeverUsesEnumParsing()
    {
        var (run, _) = Run(AllStorages);
        var text = Converter(run, "OrderStatus_AsString_");

        await Assert.That(text).Contains("global::Shop.OrderStatus.Draft => \"draft\",");
        await Assert.That(text).Contains("global::Shop.OrderStatus.HTTPError => \"http_error\",");
        await Assert.That(text).Contains("case \"http_error\":");
        await Assert
            .That(text)
            .Contains("FromProviderOrThrow(string value, string column, string table)");
        await Assert.That(text).DoesNotContain("Enum.Parse");
        await Assert.That(text).DoesNotContain("ToString()");
        await Assert.That(text).DoesNotContain("GetNames");
    }

    [Test]
    public async Task TheDefaultNamingIsPascalCaseAndAsDeclaredKeepsTheMemberName()
    {
        var (pascal, _) = Run("""Field<OrderStatus>("_status").AsString();""");
        var (declared, _) = Run(
            """Field<OrderStatus>("_status").AsString(EnumNaming.AsDeclared);"""
        );

        await Assert
            .That(Converter(pascal, "OrderStatus_AsString_"))
            .Contains("HTTPError => \"HttpError\",");
        await Assert
            .That(Converter(declared, "OrderStatus_AsString_"))
            .Contains("HTTPError => \"HTTPError\",");
    }

    [Test]
    public async Task CustomNamesAreTakenFromTheLambda()
    {
        var (run, output) = Run(
            """
            Field<OrderStatus>("_status").AsString(names => names
                .Name(OrderStatus.Draft, "d")
                .Name(OrderStatus.Placed, "p")
                .Name(OrderStatus.HTTPError, "h"));
            """
        );

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();
        await Assert.That(Converter(run, "OrderStatus_AsString_")).Contains("Draft => \"d\",");
        await Assert.That(Registry(run)).Contains(">(\"string:d,p,h\");");
    }

    [Test]
    public async Task TwoPoliciesThatGiveTheSameNamesShareOneConverter()
    {
        var (run, _) = Run(
            """
            Field<OrderStatus>("_status").AsString(EnumNaming.AsDeclared);
            Field<OrderStatus?>("_previous").AsString(EnumNaming.AsDeclared);
            """
        );

        await Assert.That(Converters(run)).Count().IsEqualTo(1);
    }

    [Test]
    public async Task OneEnumStoredTwoWaysGetsTwoConverters()
    {
        var (run, output) = Run(
            """
            Field<OrderStatus>("_status").AsString();
            Field<OrderStatus?>("_previous").AsString(EnumNaming.SnakeCase);
            """
        );

        await Assert.That(Problems(output)).IsEmpty();
        await Assert.That(Converters(run)).Count().IsEqualTo(2);
    }

    [Test]
    public async Task IntegerStorageUsesTheProviderTypeOfTheUnderlyingTypeAndChecksDeclaredValues()
    {
        var (run, _) = Run(AllStorages);

        var level = Converter(run, "Level_AsInteger_");
        var big = Converter(run, "Big_AsInteger_");

        await Assert.That(level).Contains("IValueConverter<global::Shop.Level, short>");
        await Assert.That(level).Contains("(short)value;");
        await Assert.That(level).Contains("value is 1 or 2;");
        await Assert.That(big).Contains("IValueConverter<global::Shop.Big, long>");
        await Assert.That(big).Contains("value is 1L or 5000000000L;");
    }

    [Test]
    public async Task AFlagsEnumChecksItsDeclaredBits()
    {
        var (run, _) = Run(AllStorages);

        await Assert.That(Converter(run, "Permissions_AsInteger_")).Contains("(value & ~7) == 0;");
    }

    [Test]
    public async Task HydrationReadsThroughTheConvertersCheckedMethodNamingColumnAndTable()
    {
        var (run, _) = Run(AllStorages);
        var persistence = Generated(run, "OrderMapping.g.cs");

        await Assert.That(persistence).Contains(".FromProviderOrThrow(reader.GetString(");
        await Assert.That(persistence).Contains("\"status\", \"shop.orders\")");
        await Assert.That(persistence).Contains(".FromProviderOrThrow(reader.GetInt16(");
        await Assert.That(persistence).Contains(".FromProviderOrThrow(reader.GetInt32(");
        await Assert.That(persistence).Contains(".FromProviderOrThrow(reader.GetInt64(");
    }

    [Test]
    public async Task ANativeEnumBindsWithItsDatabaseTypeAndANullWithTheTypedNull()
    {
        var (run, _) = Run(AllStorages);
        var persistence = Generated(run, "OrderMapping.g.cs");

        await Assert.That(persistence).Contains("sink.AddWithDatabaseType(");
        await Assert.That(persistence).Contains("\"billing.order_status\")");
        await Assert
            .That(persistence)
            .Contains("sink.AddNullWithDatabaseType(\"billing.order_status\");");
        await Assert.That(persistence).Contains("sink.Add<string>(");
        await Assert.That(persistence).Contains("sink.Add<short>(");
    }

    [Test]
    public async Task ANullableTextEnumBindsItsTypedNull()
    {
        var (run, _) = Run("""Field<OrderStatus?>("_previous").AsString();""");

        await Assert.That(Generated(run, "OrderMapping.g.cs")).Contains("sink.AddNull<string>();");
    }

    [Test]
    public async Task TheCriteriaDescriptorOfAnEnumIsNeverATextColumn()
    {
        var (run, _) = Run(AllStorages);
        var columns = Generated(run, "OrderMapping.Columns.g.cs");

        await Assert
            .That(columns)
            .Contains("Column<global::Shop.Order, global::Shop.OrderStatus> Status");
        await Assert
            .That(columns)
            .Contains("Column<global::Shop.Order, global::Shop.OrderStatus> Previous");
        await Assert.That(columns).DoesNotContain("TextColumn");
        await Assert.That(columns).Contains("sink.AddWithDatabaseType(");
    }

    [Test]
    public async Task AnEnumWithNoStorageCallIsStoredAsAnInteger()
    {
        var (run, output) = Run("""Field<OrderStatus>("_status");""");

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();
        await Assert.That(Converter(run, "OrderStatus_AsInteger_")).Contains("(int)value;");
    }

    [Test]
    public async Task TheRegistryRegistersEachStorageByItsKey()
    {
        var (run, _) = Run(AllStorages);
        var registry = Registry(run);

        await Assert
            .That(registry)
            .Contains(
                "catalog.AddEnumConversion<global::Shop.OrderStatus, string, global::Shop.Persistence.Shop_OrderStatus_AsString_"
            );
        await Assert.That(registry).Contains(">(\"string:draft,placed,http_error\");");
        await Assert
            .That(registry)
            .Contains(
                "catalog.AddNativeEnumConversion<global::Shop.OrderStatus, global::Shop.Persistence.Shop_OrderStatus_AsNativeEnum_"
            );
        await Assert
            .That(registry)
            .Contains(
                ">(\"native:billing.order_status:Draft,Placed,HttpError\", \"billing.order_status\");"
            );
        await Assert
            .That(registry)
            .Contains("catalog.AddEnumConversion<global::Shop.Level, short, ");
        await Assert.That(registry).Contains(">(\"int16:1,2\");");
        await Assert.That(registry).Contains(">(\"int32:flags:7\");");
        await Assert.That(registry).Contains(">(\"int64:1,5000000000\");");
    }

    [Test]
    public async Task TheRegistryRegistersTheDdlDefinitionOfEachEnumColumn()
    {
        var (run, _) = Run(AllStorages);
        var registry = Registry(run);
        const string definition = "catalog.AddEnumColumn(global::Torpor.Sql.Enums.";

        await Assert
            .That(registry)
            .Contains(
                definition
                    + "TextEnumColumn.Of(\"shop\", \"orders\", \"status\", \"orders_status_enum_check\", \"draft\", \"placed\", \"http_error\"));"
            );
        await Assert
            .That(registry)
            .Contains(
                definition
                    + "NativeEnumColumn.Of(\"shop\", \"orders\", \"previous\", \"billing.order_status\", \"Draft\", \"Placed\", \"HttpError\"));"
            );
        await Assert
            .That(registry)
            .Contains(
                definition
                    + "FlagsEnumColumn.Of(\"shop\", \"orders\", \"permissions\", \"orders_permissions_enum_check\", 7));"
            );
        await Assert
            .That(registry)
            .Contains(
                definition
                    + "NumericEnumColumn.Of(\"shop\", \"orders\", \"level\", \"orders_level_enum_check\", 1, 2));"
            );
        await Assert
            .That(registry)
            .Contains(
                definition
                    + "NumericEnumColumn.Of(\"shop\", \"orders\", \"big\", \"orders_big_enum_check\", 1, 5000000000));"
            );
    }

    [Test]
    public async Task TwoEnumsNamedStatusInTwoNamespacesNeverCollide()
    {
        var (run, output) = Run(
            """
            Field<Shop.Shipping.Status>("_shipping").AsString();
            Field<Shop.Billing.Status>("_billing").AsString();
            """
        );

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();
        await Assert.That(Converters(run)).Count().IsEqualTo(2);
        await Assert
            .That(Converters(run).Select(tree => tree.FilePath).Distinct())
            .Count()
            .IsEqualTo(2);
    }

    [Test]
    public async Task AFlagsEnumAsTextIsRefused()
    {
        var (run, output) = Run("""Field<Permissions>("_permissions").AsString();""");

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0064"], CollectionOrdering.Matching);
        await Assert.That(Problems(output)).IsEmpty();
    }

    [Test]
    public async Task AFlagsEnumAsANativeEnumIsRefused()
    {
        var (run, _) = Run("""Field<Permissions>("_permissions").AsNativeEnum("permission");""");

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0064"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task TwoMembersWithOneValueAsTextAreRefusedButAsAnIntegerAreAccepted()
    {
        var (text, output) = Run("""Field<Alias>("_alias").AsString();""");
        var (integer, _) = Run("""Field<Alias>("_alias").AsInteger();""");

        await Assert.That(Ids(text)).IsEquivalentTo(["TORP0065"], CollectionOrdering.Matching);
        await Assert.That(Problems(output)).IsEmpty();
        await Assert.That(integer.Diagnostics).IsEmpty();
    }

    [Test]
    public async Task AStorageMethodWithConvertedByOrWithAnotherStorageMethodIsRefused()
    {
        var (withConverter, _) = Run(
            """Field<OrderStatus>("_status").AsString().ConvertedBy<OrderStatusConverter, string>();"""
        );

        var (reversed, _) = Run(
            """Field<OrderStatus>("_status").ConvertedBy<OrderStatusConverter, string>().AsString();"""
        );

        var (two, output) = Run("""Field<OrderStatus>("_status").AsString().AsInteger();""");

        await Assert
            .That(Ids(withConverter))
            .IsEquivalentTo(["TORP0066"], CollectionOrdering.Matching);
        await Assert.That(Ids(reversed)).IsEquivalentTo(["TORP0066"], CollectionOrdering.Matching);
        await Assert.That(Ids(two)).IsEquivalentTo(["TORP0066"], CollectionOrdering.Matching);
        await Assert.That(Problems(output)).IsEmpty();
    }

    [Test]
    public async Task TheSameStorageMethodTwiceIsARepeatedSettingOnly()
    {
        var (run, _) = Run("""Field<OrderStatus>("_status").AsString().AsString();""");

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0013"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task AnUnsignedLongEnumHasNoIntegerStorage()
    {
        var (byDefault, output) = Run("""Field<Huge>("_huge");""");
        var (stated, _) = Run("""Field<Huge>("_huge").AsInteger();""");
        var (text, _) = Run("""Field<Huge>("_huge").AsString();""");

        await Assert.That(Ids(byDefault)).IsEquivalentTo(["TORP0067"], CollectionOrdering.Matching);
        await Assert.That(Ids(stated)).IsEquivalentTo(["TORP0067"], CollectionOrdering.Matching);
        await Assert.That(text.Diagnostics).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();
    }

    [Test]
    [Arguments("a.b.c")]
    [Arguments("a..b")]
    [Arguments(".a")]
    [Arguments("a b")]
    [Arguments("\\\"quoted\\\"")]
    public async Task ANativeTypeNameThatIsNotAnIdentifierIsRefused(string name)
    {
        var (run, _) = Run($$"""Field<OrderStatus>("_status").AsNativeEnum("{{name}}");""");

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0102"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ANativeTypeNameMustBeAConstantAndNotEmpty()
    {
        var (variable, _) = Run("""Field<OrderStatus>("_status").AsNativeEnum(Variable);""");

        var (empty, _) = Run("""Field<OrderStatus>("_status").AsNativeEnum(" ");""");

        await Assert.That(Ids(variable)).Contains("TORP0002");
        await Assert.That(Ids(empty)).IsEquivalentTo(["TORP0019"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task AMixedCaseAndASchemaQualifiedNativeTypeNameAreAccepted()
    {
        var (run, output) = Run(
            """
            Field<OrderStatus>("_status").AsNativeEnum("OrderStatus");
            Field<OrderStatus?>("_previous").AsNativeEnum("billing.OrderStatus");
            """
        );

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();
    }

    [Test]
    public async Task APolicyThatGivesTwoMembersOneNameIsRefused()
    {
        var (run, _) = Run("""Field<Clash>("_clash").AsString(EnumNaming.SnakeCase);""");
        var (declared, _) = Run("""Field<Clash>("_clash").AsString(EnumNaming.AsDeclared);""");

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0103"], CollectionOrdering.Matching);
        await Assert.That(declared.Diagnostics).IsEmpty();
    }

    [Test]
    public async Task ACustomNameThatIsRepeatedOrEmptyIsRefused()
    {
        var (repeated, _) = Run(
            """
            Field<OrderStatus>("_status").AsString(names => names
                .Name(OrderStatus.Draft, "x")
                .Name(OrderStatus.Placed, "x")
                .Name(OrderStatus.HTTPError, "y"));
            """
        );

        var (empty, _) = Run(
            """
            Field<OrderStatus>("_status").AsString(names => names
                .Name(OrderStatus.Draft, " ")
                .Name(OrderStatus.Placed, "p")
                .Name(OrderStatus.HTTPError, "y"));
            """
        );

        await Assert.That(Ids(repeated)).IsEquivalentTo(["TORP0103"], CollectionOrdering.Matching);
        await Assert.That(Ids(empty)).IsEquivalentTo(["TORP0103"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task CustomNamesThatMissAMemberNameOneTwiceOrAreNotAChainAreRefused()
    {
        var (missing, _) = Run(
            """
            Field<OrderStatus>("_status").AsString(names => names
                .Name(OrderStatus.Draft, "d")
                .Name(OrderStatus.Placed, "p"));
            """
        );

        var (twice, _) = Run(
            """
            Field<OrderStatus>("_status").AsString(names => names
                .Name(OrderStatus.Draft, "d")
                .Name(OrderStatus.Draft, "e")
                .Name(OrderStatus.Placed, "p")
                .Name(OrderStatus.HTTPError, "h"));
            """
        );

        var (computed, output) = Run(
            """
            Field<OrderStatus>("_status").AsString(names => names
                .Name(OrderStatus.Draft, Variable)
                .Name(OrderStatus.Placed, "p")
                .Name(OrderStatus.HTTPError, "h"));
            """
        );

        var (block, _) = Run(
            """
            Field<OrderStatus>("_status").AsString(names => { names.Name(OrderStatus.Draft, "d"); });
            """
        );

        await Assert.That(Ids(missing)).Contains("TORP0104");
        await Assert.That(Ids(twice)).Contains("TORP0104");
        await Assert.That(Ids(computed)).IsEquivalentTo(["TORP0104"], CollectionOrdering.Matching);
        await Assert.That(Ids(block)).IsEquivalentTo(["TORP0104"], CollectionOrdering.Matching);
        await Assert.That(Problems(output)).IsEmpty();
    }

    [Test]
    public async Task ANativeLabelLongerThanSixtyThreeBytesIsRefusedButAsTextIsAccepted()
    {
        var (native, _) = Run("""Field<LongLabel>("_label").AsNativeEnum("label");""");
        var (text, _) = Run("""Field<LongLabel>("_label").AsString();""");

        await Assert.That(Ids(native)).IsEquivalentTo(["TORP0105"], CollectionOrdering.Matching);
        await Assert.That(text.Diagnostics).IsEmpty();
    }

    [Test]
    public async Task ANamingPolicyThatIsNoValueOfTheEnumIsRefusedWithItsOwnRule()
    {
        var (run, output) = Run("""Field<OrderStatus>("_status").AsString((EnumNaming)42);""");

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0107"], CollectionOrdering.Matching);
        await Assert.That(Problems(output)).IsEmpty();
    }

    [Test]
    public async Task ANonConstantNamingPolicyIsRefused()
    {
        var (run, _) = Run("""Field<OrderStatus>("_status").AsString(Policy);""");

        await Assert.That(Ids(run)).Contains("TORP0002");
    }

    [Test]
    public async Task AnEnumWithNoMembersIsRefusedInEveryStorageExceptAsFlags()
    {
        var (byDefault, output) = Run("""Field<Nothing>("_nothing");""");
        var (integer, _) = Run("""Field<Nothing>("_nothing").AsInteger();""");
        var (text, _) = Run("""Field<Nothing>("_nothing").AsString();""");
        var (native, _) = Run("""Field<Nothing>("_nothing").AsNativeEnum("nothing");""");
        var (flags, flagsOutput) = Run("""Field<NoFlags>("_noFlags");""");

        await Assert.That(Ids(byDefault)).IsEquivalentTo(["TORP0106"], CollectionOrdering.Matching);
        await Assert.That(Ids(integer)).IsEquivalentTo(["TORP0106"], CollectionOrdering.Matching);
        await Assert.That(Ids(text)).IsEquivalentTo(["TORP0106"], CollectionOrdering.Matching);
        await Assert.That(Ids(native)).IsEquivalentTo(["TORP0106"], CollectionOrdering.Matching);
        await Assert.That(Problems(output)).IsEmpty();
        await Assert.That(flags.Diagnostics).IsEmpty();
        await Assert.That(Problems(flagsOutput)).IsEmpty();
        await Assert.That(Converter(flags, "NoFlags_AsInteger_")).Contains("(value & ~0) == 0;");
    }

    [Test]
    public async Task NamesThatJoinToTheSameTextHaveDifferentStorageKeysAndConverters()
    {
        var (run, output) = Run(
            """
            Field<Pair>("_pairA").AsString(names => names
                .Name(Pair.First, "a,b")
                .Name(Pair.Second, "c"));
            Field<Pair>("_pairB").AsString(names => names
                .Name(Pair.First, "a")
                .Name(Pair.Second, "b,c"));
            """
        );

        var registry = Registry(run);

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();
        await Assert.That(Converters(run)).Count().IsEqualTo(2);
        await Assert.That(registry).Contains(">(\"string:a\\\\,b,c\");");
        await Assert.That(registry).Contains(">(\"string:a,b\\\\,c\");");
    }

    [Test]
    public async Task AnUndeclaredValueIsRefusedOnTheWriteOfAnIntegerAndOfAFlagsEnum()
    {
        var (run, _) = Run(AllStorages);

        await Assert
            .That(Converter(run, "Level_AsInteger_"))
            .Contains("return IsDeclared(provider) ? provider : throw new");
        await Assert
            .That(Converter(run, "Permissions_AsInteger_"))
            .Contains("return IsDeclared(provider) ? provider : throw new");
    }

    [Test]
    [Arguments(63, true)]
    [Arguments(64, false)]
    public async Task EachPartOfANativeTypeNameIsLimitedToSixtyThreeBytes(int length, bool accepted)
    {
        var name = new string('t', length);

        var (plain, _) = Run($$"""Field<OrderStatus>("_status").AsNativeEnum("{{name}}");""");
        var (qualified, _) = Run(
            $$"""Field<OrderStatus>("_status").AsNativeEnum("{{name}}.mood");"""
        );

        await Assert.That(plain.Diagnostics.Length == 0).IsEqualTo(accepted);
        await Assert.That(qualified.Diagnostics.Length == 0).IsEqualTo(accepted);
    }

    private static (GeneratorDriverRunResult Run, Compilation Output) Run(string members)
    {
        var domain = GeneratorHarness.CompileReferenceAssembly(Domain);

        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(
                GeneratorHarness.CompilationAgainst(domain, Mapping(members)),
                out var output,
                out _
            );

        return (driver.GetRunResult(), output);
    }

    private static string Mapping(string members) => $$"""
        #pragma warning disable CS0414

        using System;
        using Shop;
        using Torpor.Conversion;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        {{ConverterSource}}

        public sealed class OrderMapping : ClassMapping<Order>
        {
            private static readonly string Variable = "order_status";
            private static readonly EnumNaming Policy = EnumNaming.SnakeCase;

            public OrderMapping()
            {
                Schema("shop");
                Table("orders");
                Id<Guid>("_id");
                {{members}}
            }
        }
        """;

    private static List<SyntaxTree> Converters(GeneratorDriverRunResult run) =>
        [.. run.GeneratedTrees.Where(tree => tree.FilePath.Contains("Torpor.Enums."))];

    private static string Converter(GeneratorDriverRunResult run, string name) =>
        Converters(run).Single(tree => tree.FilePath.Contains(name)).ToString();

    private static string Generated(GeneratorDriverRunResult run, string file) =>
        run
            .GeneratedTrees.Single(tree => tree.FilePath.EndsWith(file, StringComparison.Ordinal))
            .ToString();

    private static string Registry(GeneratorDriverRunResult run) =>
        Generated(run, "TorporMappings.g.cs");

    private static List<string> Ids(GeneratorDriverRunResult run) =>
        [.. run.Diagnostics.Select(diagnostic => diagnostic.Id).OrderBy(id => id)];

    private static List<string> Problems(Compilation output) =>
        [
            .. output
                .GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning)
                .Select(diagnostic => diagnostic.ToString()),
        ];
}
