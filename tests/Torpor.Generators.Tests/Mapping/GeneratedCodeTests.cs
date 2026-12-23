using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using TUnit.Assertions.Enums;

namespace Torpor.Generators.Tests.Mapping;

public sealed class GeneratedCodeTests
{
    private const string Converters = """
        namespace Shop.Persistence;

        public sealed class NotesConverter : Torpor.Conversion.IValueConverter<string, string>
        {
            public static string ToProvider(string value) => value;

            public static string FromProvider(string value) => value;
        }

        public sealed class GuidConverter : Torpor.Conversion.IValueConverter<System.Guid, string>
        {
            public static string ToProvider(System.Guid value) => value.ToString();

            public static System.Guid FromProvider(string value) => System.Guid.Parse(value);
        }
        """;

    [Test]
    public async Task ValidMappingCompilesWithoutDiagnostics()
    {
        var (run, output) = GeneratorHarness.Run(ShopSources.Mapping(ShopSources.ValidBody));

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(WarningsAndErrors(output)).IsEmpty();

        await Assert
            .That(
                string.Join(
                    ",",
                    run.GeneratedTrees.Select(tree => tree.FilePath.Split('/', '\\').Last())
                )
            )
            .IsEqualTo(
                "Shop.Persistence.OrderMapping.g.cs,Shop.Persistence.OrderMapping.Columns.g.cs,TorporMappings.g.cs"
            );
    }

    [Test]
    public async Task LiftedConvertersOfNullableFieldsCompileWithoutWarnings()
    {
        const string body = """
            Table("orders");
            Id<Guid>("_id");
            Field<Guid?>("_optionalId").ConvertedBy<GuidConverter, Guid, string>();
            Field<string?>("_notes").ConvertedBy<NotesConverter, string, string>();
            """;

        var (run, output) = GeneratorHarness.Run(ShopSources.Mapping(body), Converters);

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(WarningsAndErrors(output)).IsEmpty();

        var generated = string.Join("\n", run.GeneratedTrees.Select(tree => tree.ToString()));

        await Assert
            .That(generated)
            .Contains(
                "__FromProvider<global::Shop.Persistence.GuidConverter, global::System.Guid, string>"
            );
    }

    [Test]
    public async Task InstanceConverterOnNullableFieldRaisesNullabilityWarning()
    {
        const string body = """
            Table("orders");
            Id<Guid>("_id");
            Field<string?>("_notes").ConvertedBy<NotesConverter, string>();
            """;

        var (run, output) = GeneratorHarness.Run(ShopSources.Mapping(body), Converters);
        var problems = WarningsAndErrors(output);

        await Assert
            .That(run.Diagnostics.Select(diagnostic => diagnostic.Id))
            .IsEquivalentTo(["TORP0021"], CollectionOrdering.Matching);

        await Assert.That(problems.Count).IsEqualTo(1);
        await Assert.That(problems[0]).Contains("CS8631");
    }

    [Test]
    public async Task ConverterWithIEnumerableProviderTypeDisablesUpdateSlices()
    {
        const string converter = """
            namespace Shop.Persistence;

            public sealed class ItemsConverter
                : Torpor.Conversion.IValueConverter<string, System.Collections.IEnumerable>
            {
                public static System.Collections.IEnumerable ToProvider(string value) => value;

                public static string FromProvider(System.Collections.IEnumerable value) =>
                    value.ToString() ?? string.Empty;
            }
            """;

        const string body = """
            Table("orders");
            Id<Guid>("_id");
            Field<string>("_notes").ConvertedBy<ItemsConverter, System.Collections.IEnumerable>();
            """;

        var (run, output) = GeneratorHarness.Run(ShopSources.Mapping(body), converter);

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(WarningsAndErrors(output)).IsEmpty();

        var generated = string.Join("\n", run.GeneratedTrees.Select(tree => tree.ToString()));

        await Assert.That(generated).DoesNotContain("SupportsUpdateSlices => true");
    }

    [Test]
    public async Task InstanceConverterOnNullableValueTypeFieldRaisesConstraintError()
    {
        const string body = """
            Table("orders");
            Id<Guid>("_id");
            Field<Guid?>("_optionalId").ConvertedBy<GuidConverter, string>();
            """;

        var (run, output) = GeneratorHarness.Run(ShopSources.Mapping(body), Converters);
        var problems = WarningsAndErrors(output);

        await Assert
            .That(run.Diagnostics.Select(diagnostic => diagnostic.Id))
            .IsEquivalentTo(["TORP0021"], CollectionOrdering.Matching);

        await Assert.That(problems.Count).IsEqualTo(1);
        await Assert.That(problems[0]).Contains("CS0311");
    }

    [Test]
    public async Task LiftedConverterOnNonNullableReferenceFieldIsAccepted()
    {
        const string body = """
            Table("orders");
            Id<Guid>("_id");
            Field<string>("_notes").ConvertedBy<NotesConverter, string, string>();
            """;

        var (run, output) = GeneratorHarness.Run(ShopSources.Mapping(body), Converters);

        await Assert.That(run.Diagnostics).IsEmpty();

        // Accepted by the generator; the compiler can only flag the receiver's nullability.
        var problems = WarningsAndErrors(output);

        await Assert.That(problems.Count).IsEqualTo(1);
        await Assert.That(problems[0]).Contains("CS8620");
    }

    [Test]
    public async Task EscapesNamesInGeneratedLiterals()
    {
        const string body = """
            Table("weird\"table\\name");
            Id<Guid>("_id").Column("i\"d");
            """;

        var (run, output) = GeneratorHarness.Run(ShopSources.Mapping(body));

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(WarningsAndErrors(output)).IsEmpty();
    }

    [Test]
    public async Task DeclaresAccessorsOnTheDeclaringType()
    {
        var source = PersistenceSource(ShopSources.ValidBody);

        await Assert.That(source).Contains("ref int Version(global::Shop.Entity entity)");
        await Assert.That(source).Contains("Name = \"<Number>k__BackingField\"");

        await Assert
            .That(source)
            .Contains("ref decimal TotalAmount(ref global::Shop.Money component)");
    }

    [Test]
    public async Task NamesGeneratedTypesAfterTheMapping()
    {
        var source = PersistenceSource(ShopSources.ValidBody);

        await Assert.That(source).Contains("internal readonly struct OrderSnapshot");
        await Assert.That(source).Contains("internal sealed class OrderPersistence");
    }

    [Test]
    public async Task RegistersEveryMappingInTheAssemblyNamespace()
    {
        var (run, _) = GeneratorHarness.Run(ShopSources.Mapping(ShopSources.ValidBody));

        var registry = GeneratedSource(run, "TorporMappings.g.cs");

        await Assert.That(registry).Contains("namespace Shop.Persistence;");

        await Assert
            .That(registry)
            .Contains(
                "catalog.Add<global::Shop.Persistence.OrderPersistence, global::Shop.Order, "
                    + "global::System.Guid, global::Shop.Persistence.OrderSnapshot>();"
            );

        await Assert
            .That(registry)
            .Contains(
                "Verify<global::Shop.Persistence.OrderPersistence, global::Shop.Order, "
                    + "global::System.Guid, global::Shop.Persistence.OrderSnapshot>(failures);"
            );
    }

    [Test]
    public async Task InheritedAutoPropertyMapsThroughItsBackingField()
    {
        const string body =
            ShopSources.ValidBody
            + """

                Field<int>("<Revision>k__BackingField").DeclaredOn<Entity>();
                """;

        var (run, output) = GeneratorHarness.Run(ShopSources.Mapping(body));
        var source = GeneratedSource(run, "OrderMapping.g.cs");

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(WarningsAndErrors(output)).IsEmpty();
        await Assert.That(source).Contains("ref int Revision(global::Shop.Entity entity)");
        await Assert.That(source).Contains("Name = \"<Revision>k__BackingField\"");
        await Assert.That(source).Contains("\"revision\"");
    }

    [Test]
    public async Task ResolvesArgumentsByParameterAndParenthesizedLambdas()
    {
        const string body = """
            Table(name: "orders");
            Id<Guid>(field: "_id");
            Property((order) => order.Number).Column(name: "number");
            Component<Money>(map: (total) => total.Property((money) => money.Amount), field: "_total");
            """;

        var (run, output) = GeneratorHarness.Run(ShopSources.Mapping(body));
        var source = GeneratedSource(run, "OrderMapping.g.cs");

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(WarningsAndErrors(output)).IsEmpty();

        await Assert
            .That(source)
            .Contains("ref decimal TotalAmount(ref global::Shop.Money component)");
    }

    [Test]
    public async Task MappingInTheGlobalNamespaceGeneratesAndRegisters()
    {
        const string source = """
            using System;
            using Shop;
            using Torpor.Mapping;

            public sealed class OrderMapping : ClassMapping<Order>
            {
                public OrderMapping()
                {
                    Table("orders");
                    Id<Guid>("_id");
                }
            }
            """;

        var (run, output) = GeneratorHarness.Run(source);
        var registry = GeneratedSource(run, "TorporMappings.g.cs");

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(WarningsAndErrors(output)).IsEmpty();

        await Assert
            .That(string.Join(",", run.GeneratedTrees.Select(tree => FileName(tree))))
            .IsEqualTo("OrderMapping.g.cs,OrderMapping.Columns.g.cs,TorporMappings.g.cs");

        await Assert
            .That(registry)
            .Contains(
                "catalog.Add<global::OrderPersistence, global::Shop.Order, global::System.Guid, "
                    + "global::OrderSnapshot>();"
            );
    }

    [Test]
    public async Task CachesTheShapeWithTheIdentifierAsKey()
    {
        var source = PersistenceSource(ShopSources.ValidBody);

        await Assert
            .That(source)
            .Contains(
                "private static readonly global::Torpor.Sql.EntityShape CachedShape =\n"
                    + "        global::Torpor.Sql.EntityShape.Create(\n"
                    + "            global::Torpor.Sql.TableName.From(\"orders\"),\n"
                    + "            new string[] { \"id\", \"number\", \"notes\", \"version\", \"total_amount\" },\n"
                    + "            new string[] { \"id\" });"
            );
    }

    [Test]
    public async Task NonNullableReferenceColumnRejectsNull()
    {
        const string body = """
            Table("orders");
            Id<Guid>("_id");
            Field<string>("_notes");
            """;

        var (run, output) = GeneratorHarness.Run(ShopSources.Mapping(body));
        var source = GeneratedSource(run, "OrderMapping.g.cs");

        await Assert.That(WarningsAndErrors(output)).IsEmpty();

        await Assert
            .That(source)
            .Contains(
                "reader.IsDBNull(ordinal1) ? throw new global::System.InvalidOperationException("
                    + "\"Column notes of orders is NULL but field _notes (string) is not nullable\")"
            );
    }

    [Test]
    public async Task ObliviousReferenceColumnReadsNullWithoutWarnings()
    {
        // The converter is declared with nullable annotations, the mapping without them: the
        // generated code reads the field as string? and calls the converter as declared.
        const string converter = """
            namespace Shop.Persistence;

            public sealed class TrimConverter : Torpor.Conversion.IValueConverter<string, string>
            {
                public static string ToProvider(string value) => value;

                public static string FromProvider(string value) => value.Trim();
            }
            """;

        const string body = """
            Table("orders");
            Id<Guid>("_id");
            Field<string>("_notes").ConvertedBy<TrimConverter, string>();
            """;

        var mapping = "#nullable disable\n" + ShopSources.Mapping(body);
        var (run, output) = GeneratorHarness.Run(mapping, converter);
        var source = GeneratedSource(run, "OrderMapping.g.cs");

        // TORP0020 is reported, yet the code is generated with the read-as-null fallback.
        await Assert
            .That(run.Diagnostics.Select(diagnostic => diagnostic.Id))
            .IsEquivalentTo(["TORP0020"], CollectionOrdering.Matching);

        await Assert.That(WarningsAndErrors(output)).IsEmpty();
        await Assert.That(source).Contains("reader.IsDBNull(ordinal1) ? default(string?) :");
    }

    [Test]
    public async Task ComponentFieldNamesAloneAreNotReserved()
    {
        const string body = """
            Table("orders");
            Id<Guid>("_id");
            Component<Tally>("_total", tally => { tally.Field<int>("_toString"); tally.Field<int>("_type"); });
            """;

        var (run, output) = GeneratorHarness.Run(ShopSources.Mapping(body));
        var source = GeneratedSource(run, "OrderMapping.g.cs");

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(WarningsAndErrors(output)).IsEmpty();

        await Assert
            .That(source)
            .Contains("ref int TotalToString(ref global::Shop.Tally component)");
    }

    [Test]
    [Arguments("Remark", "string?", false, "")]
    [Arguments("LegacyRemark", "string", false, "")]
    [Arguments("LegacyRemark", "string?", false, "")]
    [Arguments("Remark", "string", true, "")]
    [Arguments("LegacyRemark", "string", true, "TORP0020")]
    public async Task ComponentNullabilityMatchesOrIsOblivious(
        string component,
        string fieldType,
        bool obliviousMapping,
        string expectedDiagnostics
    )
    {
        var body = $$"""
            Table("orders");
            Id<Guid>("_id");
            Component<{{component}}>("_remark", remark => remark.Field<{{fieldType}}>("_note"));
            """;

        var prefix = obliviousMapping ? "#nullable disable\n" : "";
        var mapping = prefix + ShopSources.Mapping(body);
        var (run, output) = GeneratorHarness.Run(mapping);
        var reported = string.Join(",", run.Diagnostics.Select(diagnostic => diagnostic.Id));

        // Only a column whose effective type stays oblivious is reported (TORP0020), and it is
        // generated all the same.
        await Assert.That(reported).IsEqualTo(expectedDiagnostics);
        await Assert.That(run.GeneratedTrees).IsNotEmpty();
        await Assert.That(WarningsAndErrors(output)).IsEmpty();
    }

    [Test]
    public async Task ObliviousComponentMappingFollowsTheRealField()
    {
        // The mapping is oblivious, so TORP0015 accepts it; hydration must still reject NULL,
        // because the real struct field is a non-nullable string.
        var body = """
            Table("orders");
            Id<Guid>("_id");
            Component<StrictRemark>("_remark", remark => remark.Field<string>("_note"));
            """;

        var (run, output) = GeneratorHarness.Run("#nullable disable\n" + ShopSources.Mapping(body));
        var source = GeneratedSource(run, "OrderMapping.g.cs");

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(WarningsAndErrors(output)).IsEmpty();
        await Assert.That(source).Contains("is not nullable");
    }

    [Test]
    public async Task IgnoresClassesThatAreNotMappings()
    {
        var (run, _) = GeneratorHarness.Run(
            "namespace Other; public sealed class Plain : System.Exception { }"
        );

        await Assert.That(run.GeneratedTrees).IsEmpty();
        await Assert.That(run.Diagnostics).IsEmpty();
    }

    private static string PersistenceSource(string body)
    {
        var (run, _) = GeneratorHarness.Run(ShopSources.Mapping(body));

        return GeneratedSource(run, "OrderMapping.g.cs");
    }

    private static string GeneratedSource(GeneratorDriverRunResult run, string fileSuffix) =>
        run
            .GeneratedTrees.Single(tree =>
                tree.FilePath.EndsWith(fileSuffix, System.StringComparison.Ordinal)
            )
            .ToString();

    private static string FileName(SyntaxTree tree) => tree.FilePath.Split('/', '\\').Last();

    private static List<string> WarningsAndErrors(Compilation output) =>
        output
            .GetDiagnostics()
            .Where(diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning)
            .Select(diagnostic => diagnostic.ToString())
            .ToList();
}
