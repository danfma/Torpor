using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Tests.Mapping;

public sealed class DiagnosticTests
{
    private const string NotesConverter = """
        public sealed class NotesConverter : Torpor.Mapping.Conversion.IValueConverter<string?, string>
        {
            public static string ToProvider(string? value) => value ?? "";

            public static string? FromProvider(string value) => value;
        }
        """;

    /// <summary>Nested in the mapping, so the generated sibling class cannot see it.</summary>
    private const string PrivateConverter = """
        private sealed class HiddenConverter : Torpor.Mapping.Conversion.IValueConverter<string?, string>
        {
            public static string ToProvider(string? value) => value ?? "";

            public static string? FromProvider(string value) => value;
        }
        """;

    /// <summary>Each bad mapping with the exact, sorted list of diagnostics it reports.</summary>
    public static IEnumerable<(string Ids, string Members)> BadMappings()
    {
        yield return ("TORP0001", Constructor("""Table("t"); Id<Guid>("_id"); if (true) { }"""));

        yield return ("TORP0001", Constructor("""Table("t"); Id<Guid>("_id"); var unused = 1;"""));

        // An invalid Table(...) is still a Table call: no TORP0004 on top of TORP0002.
        yield return (
            "TORP0002",
            Constructor("""Table(nameof(Order).ToLower()); Id<Guid>("_id");""")
        );

        yield return (
            "TORP0003",
            Constructor("""Table("t"); Id<Guid>("_id"); Property(o => o.Number.Trim());""")
        );

        yield return ("TORP0004", Constructor("""Id<Guid>("_id");"""));

        yield return ("TORP0004", Constructor("""Table("orders");"""));

        yield return ("TORP0005", """public OrderMapping(string table) { Table(table); }""");

        yield return (
            "TORP0006",
            Constructor(
                """Table("t"); Id<Guid>("_id").Column("x"); Field<int>("_n").Column("x");"""
            )
        );

        yield return (
            "TORP0007",
            Constructor("""Table("t"); Id<Guid>("_id"); Field<int>("_v").DeclaredOn<Customer>();""")
        );

        yield return (
            "TORP0008",
            Constructor(
                """Table("t"); Id<Guid>("_id"); Field<int>("_a"); Field<int>("A").Column("b");"""
            )
        );

        yield return (
            "TORP0009",
            Constructor(
                """Table("t"); Id<Guid>("_id"); Component<Money>("_total", total => { });"""
            )
        );

        yield return (
            "TORP0009",
            Constructor(
                """Table("t"); Id<Guid>("_id"); Component<Point>("_p", p => p.Property(x => x.X));"""
            )
        );

        // A failed call inside the component lambda is the only report: no TORP0009 on top.
        yield return (
            "TORP0001",
            Constructor(
                """Table("t"); Id<Guid>("_id"); Component<Money>("_total", total => { var x = 1; });"""
            )
        );

        yield return (
            "TORP0002",
            Constructor(
                """Table("t"); Id<Guid>("_id"); Component<Money>("_total", total => total.Field<decimal>(nameof(Money).ToLower()));"""
            )
        );

        yield return (
            "TORP0013",
            Constructor("""Table("t"); Id<Guid>("_id").Column("a").Column("b");""")
        );

        yield return (
            "TORP0013",
            Constructor(
                """Table("t"); Id<Guid>("_id"); Field<int>("_v").DeclaredOn<Entity>().DeclaredOn<Entity>();"""
            )
        );

        yield return (
            "TORP0013",
            NotesConverter
                + Constructor(
                    """Table("t"); Id<Guid>("_id"); Field<string?>("_notes").ConvertedBy<NotesConverter, string>().ConvertedBy<NotesConverter, string>();"""
                )
        );

        yield return (
            "TORP0015",
            Constructor(
                """Table("t"); Id<Guid>("_id"); Component<Money>("_total", total => total.Field<decimal>("_amount"));"""
            )
        );

        yield return (
            "TORP0015",
            Constructor(
                """Table("t"); Id<Guid>("_id"); Component<Money>("_total", total => total.Field<int>("<Amount>k__BackingField"));"""
            )
        );

        yield return (
            "TORP0016",
            Constructor(
                """Table("t"); Id<Guid>("_id"); Component<Quantity>("_quantity", quantity => quantity.Property(q => q.Value));"""
            )
        );

        yield return (
            "TORP0017",
            PrivateConverter
                + Constructor(
                    """Table("t"); Id<Guid>("_id"); Field<string?>("_notes").ConvertedBy<HiddenConverter, string>();"""
                )
        );

        yield return (
            "TORP0018",
            Constructor("""Table("t"); Id<Guid>("_id"); Property(o => o.Revision);""")
        );
    }

    /// <summary>Field names whose derived member name the generated code cannot use.</summary>
    public static IEnumerable<string> UnusableFieldNames()
    {
        yield return "my-field";
        yield return "_2x";
        yield return "_accessors";
        yield return "_instantiate";
        yield return "_toString";
        yield return "_getHashCode";
        yield return "_orderSnapshot";
        yield return "_orderPersistence";
    }

    [Test]
    [MethodDataSource(nameof(BadMappings))]
    public async Task ReportsNonExtractableMappings(string ids, string members)
    {
        await AssertRejected(ids, ShopSources.MappingClass(members));
    }

    [Test]
    [MethodDataSource(nameof(UnusableFieldNames))]
    public async Task ReportsUnusableMemberNames(string fieldName)
    {
        var members = Constructor(
            $$"""Table("t"); Id<Guid>("_id"); Field<int>("{{fieldName}}");"""
        );

        await AssertRejected("TORP0014", ShopSources.MappingClass(members));
    }

    [Test]
    public async Task ReportsFileLocalFieldTypes()
    {
        var source = ShopSources.PersistenceFile(
            """
            file sealed class Secret { }

            public sealed class OrderMapping : ClassMapping<Order>
            {
                public OrderMapping() { Table("orders"); Id<Guid>("_id"); Field<Secret?>("_secret"); }
            }
            """
        );

        await AssertRejected("TORP0017", source);
    }

    [Test]
    public async Task InheritedPropertyMessageCitesTheWorkaround()
    {
        var members = Constructor("""Table("t"); Id<Guid>("_id"); Property(o => o.Revision);""");
        var (run, _) = GeneratorHarness.Run(ShopSources.MappingClass(members));

        await Assert
            .That(
                run.Diagnostics.Single()
                    .GetMessage(System.Globalization.CultureInfo.InvariantCulture)
            )
            .IsEqualTo(
                "Property 'Revision' is declared on base class 'Shop.Entity'; map its backing field "
                    + "instead: Field<int>(\"<Revision>k__BackingField\").DeclaredOn<Shop.Entity>()"
            );
    }

    [Test]
    public async Task ReportsNestedMappings()
    {
        await AssertRejected(
            "TORP0010",
            ShopSources.PersistenceFile(
                """
                public static class Mappings
                {
                    public sealed class OrderMapping : ClassMapping<Order>
                    {
                        public OrderMapping() { Table("orders"); Id<Guid>("_id"); }
                    }
                }
                """
            )
        );
    }

    [Test]
    public async Task ReportsGenericMappings()
    {
        await AssertRejected(
            "TORP0010",
            ShopSources.PersistenceFile(
                """
                public sealed class OrderMapping<T> : ClassMapping<Order>
                {
                    public OrderMapping() { Table("orders"); Id<Guid>("_id"); }
                }
                """
            )
        );
    }

    [Test]
    public async Task ReportsPartialMappings()
    {
        var source = ShopSources.PersistenceFile(
            """
            public sealed partial class OrderMapping : ClassMapping<Order>
            {
                public OrderMapping() { Table("orders"); Id<Guid>("_id"); }
            }
            """
        );

        await AssertRejected("TORP0010", source);
    }

    [Test]
    public async Task ReportsMappingsDeclaredInTwoParts()
    {
        var first = ShopSources.PersistenceFile(
            """
            public sealed partial class OrderMapping : ClassMapping<Order>
            {
                public OrderMapping() { Table("orders"); Id<Guid>("_id"); }
            }
            """
        );

        var second = ShopSources.PersistenceFile("public sealed partial class OrderMapping { }");

        await AssertRejected("TORP0010", first, second);
    }

    [Test]
    [Arguments("OrderMap")]
    [Arguments("Mapping")]
    public async Task ReportsMappingsWithoutTheMappingSuffix(string name)
    {
        var source = ShopSources.PersistenceFile(
            $$"""
            public sealed class {{name}} : ClassMapping<Order>
            {
                public {{name}}() { Table("orders"); Id<Guid>("_id"); }
            }
            """
        );

        await AssertRejected("TORP0011", source);
    }

    [Test]
    public async Task LocatesClassDiagnosticsOnTheIdentifier()
    {
        var source = ShopSources.PersistenceFile(
            """
            public sealed class OrderMap : ClassMapping<Order>
            {
                public OrderMap() { Table("orders"); Id<Guid>("_id"); }
            }
            """
        );

        var (run, _) = GeneratorHarness.Run(source);
        var span = run.Diagnostics.Single().Location.SourceSpan;

        await Assert.That(source.Substring(span.Start, span.Length)).IsEqualTo("OrderMap");
    }

    [Test]
    [Arguments("OrderPersistence")]
    [Arguments("OrderSnapshot")]
    public async Task ReportsGeneratedTypesThatAlreadyExist(string existing)
    {
        var mapping = ShopSources.Mapping(""" Table("orders"); Id<Guid>("_id"); """);
        var conflicting = $"namespace Shop.Persistence; internal sealed class {existing} {{ }}";

        await AssertRejected("TORP0012", mapping, conflicting);
    }

    /// <summary>
    /// The generator reports exactly <paramref name="ids"/> (sorted, comma-separated, repeats
    /// included) and generates nothing.
    /// </summary>
    private static async Task AssertRejected(string ids, params string[] sources)
    {
        var (run, _) = GeneratorHarness.Run(sources);

        var reported = run
            .Diagnostics.Select(diagnostic => diagnostic.Id)
            .OrderBy(id => id, System.StringComparer.Ordinal);

        await Assert.That(string.Join(",", reported)).IsEqualTo(ids);
        await Assert.That(run.GeneratedTrees).IsEmpty();

        // Pipeline-safe locations are file + span (not tied to a SyntaxTree), so they are external.
        await Assert.That(run.Diagnostics.All(IsInSourceFile)).IsTrue();
    }

    private static bool IsInSourceFile(Diagnostic diagnostic) =>
        diagnostic
            .Location.GetLineSpan()
            .Path.StartsWith("Source", System.StringComparison.Ordinal);

    private static string Constructor(string body) => $$"""public OrderMapping() { {{body}} }""";
}
