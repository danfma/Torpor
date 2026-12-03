using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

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

    public static IEnumerable<(string Id, string Members)> BadMappings()
    {
        yield return ("TORP0001", Constructor("""Table("t"); Id<Guid>("_id"); if (true) { }"""));

        yield return ("TORP0001", Constructor("""Table("t"); Id<Guid>("_id"); var unused = 1;"""));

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
            "TORP0008",
            Constructor("""Table("t"); Id<Guid>("_id"); Field<int>("_instantiate");""")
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
    }

    [Test]
    [MethodDataSource(nameof(BadMappings))]
    public async Task ReportsNonExtractableMappings(string id, string members)
    {
        await AssertRejected(id, ShopSources.MappingClass(members));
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
    [Arguments("OrderPersistence")]
    [Arguments("OrderSnapshot")]
    public async Task ReportsGeneratedTypesThatAlreadyExist(string existing)
    {
        var mapping = ShopSources.Mapping(""" Table("orders"); Id<Guid>("_id"); """);
        var conflicting = $"namespace Shop.Persistence; internal sealed class {existing} {{ }}";

        await AssertRejected("TORP0012", mapping, conflicting);
    }

    private static async Task AssertRejected(string id, params string[] sources)
    {
        var (run, _) = GeneratorHarness.Run(sources);

        var ids = run.Diagnostics.Select(diagnostic => diagnostic.Id).ToList();

        await Assert.That(ids).Contains(id);
        await Assert.That(run.GeneratedTrees).IsEmpty();

        // Pipeline-safe locations are file + span (not tied to a SyntaxTree), so they are external.
        await Assert
            .That(
                run.Diagnostics.All(diagnostic =>
                    diagnostic
                        .Location.GetLineSpan()
                        .Path.StartsWith("Source", System.StringComparison.Ordinal)
                )
            )
            .IsTrue();
    }

    private static string Constructor(string body) => $$"""public OrderMapping() { {{body}} }""";
}
