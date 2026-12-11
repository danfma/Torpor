using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Tests.Mapping;

public sealed class DiagnosticTests
{
    private const string NotesConverter = """
        public sealed class NotesConverter : Torpor.Conversion.IValueConverter<string, string>
        {
            public static string ToProvider(string value) => value;

            public static string FromProvider(string value) => value;
        }
        """;

    private const string GuidConverter = """
        public sealed class GuidConverter : Torpor.Conversion.IValueConverter<Guid, string>
        {
            public static string ToProvider(Guid value) => value.ToString();

            public static Guid FromProvider(string value) => Guid.Parse(value);
        }
        """;

    private const string OrderIdSources = """
        public readonly record struct OrderId(Guid Value);

        public sealed class OrderIdConverter : Torpor.Conversion.IValueConverter<OrderId, Guid>
        {
            public static Guid ToProvider(OrderId value) => value.Value;

            public static OrderId FromProvider(Guid value) => new(value);
        }
        """;

    /// <summary>A converter whose provider type is a <c>Nullable&lt;T&gt;</c>.</summary>
    private const string NullableProviderConverter = """
        #pragma warning disable CS8714
        public sealed class VersionConverter : Torpor.Conversion.IValueConverter<int, long?>
        {
            public static long? ToProvider(int value) => value;

            public static int FromProvider(long? value) => (int)value!.Value;
        }
        """;

    /// <summary>Nested in the mapping, so the generated sibling class cannot see it.</summary>
    private const string PrivateConverter = """
        private sealed class HiddenConverter : Torpor.Conversion.IValueConverter<string, string>
        {
            public static string ToProvider(string value) => value;

            public static string FromProvider(string value) => value;
        }
        """;

    /// <summary>Nested in the mapping, so the generated sibling class cannot see it.</summary>
    private const string HiddenType = "private sealed class Hidden { }";

    /// <summary>A component the generated sibling class cannot see.</summary>
    private const string HiddenComponent = """
        private readonly struct HiddenAmount : IEquatable<HiddenAmount>
        {
            private readonly int _value;

            public bool Equals(HiddenAmount other) => _value == other._value;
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

        // A Table(...) or Id(...) that fails to read is still an attempt: no TORP0004 on top.
        yield return ("TORP0001", Constructor("""Table("t"); Id<Guid>("_id").Colum("x");"""));

        yield return ("TORP0001", Constructor("""Table("t").Name(); Id<Guid>("_id");"""));

        yield return ("TORP0004", Constructor("""Id<Guid>("_id");"""));

        yield return ("TORP0004", Constructor("""Table("orders");"""));

        yield return ("TORP0005", """public OrderMapping(string table) { Table(table); }""");

        yield return (
            "TORP0006",
            Constructor(
                """Table("t"); Id<Guid>("_id").Column("x"); Field<int>("_n").Column("x");"""
            )
        );

        // Query results are matched ignoring case, so "x" and "X" would claim one result column.
        yield return (
            "TORP0026",
            Constructor(
                """Table("t"); Id<Guid>("_id").Column("x"); Field<int>("_n").Column("X");"""
            )
        );

        // "x" and "x" are duplicates (TORP0006), and "X" differs from them only in case (TORP0026).
        yield return (
            "TORP0006,TORP0026",
            Constructor(
                """Table("t"); Id<Guid>("_id").Column("x"); Field<int>("_a").Column("x"); Field<int>("_b").Column("X");"""
            )
        );

        // A component's column collides by case with a scalar's.
        yield return (
            "TORP0026",
            Constructor(
                """Table("t"); Id<Guid>("_id"); Field<decimal>("_other").Column("TOTAL_AMOUNT"); Component<Money>("_total", total => total.Property(money => money.Amount));"""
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

        // Foo and foo would both become the snapshot parameter @foo.
        yield return (
            "TORP0008",
            Constructor(
                """Table("t"); Id<Guid>("_id"); Field<int>("_foo"); Field<int>("<foo>k__BackingField").Column("b");"""
            )
        );

        // A component field accessor collides with another member ignoring case.
        yield return (
            "TORP0008",
            Constructor(
                """Table("t"); Id<Guid>("_id"); Field<decimal>("_totalAMOUNT").Column("x"); Component<Money>("_total", total => total.Property(money => money.Amount));"""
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
                    """Table("t"); Id<Guid>("_id"); Field<string>("_notes").ConvertedBy<NotesConverter, string>().ConvertedBy<NotesConverter, string>();"""
                )
        );

        yield return (
            "TORP0013",
            NotesConverter
                + Constructor(
                    """Table("t"); Id<Guid>("_id"); Field<string>("_notes").ConvertedBy<NotesConverter, string, string>().ConvertedBy<NotesConverter, string>();"""
                )
        );

        // A wrong argument fails overload resolution with a single candidate: it still counts as the
        // Table call (no TORP0004) and reports only the unreadable name.
        yield return ("TORP0002", Constructor("""Table(42); Id<Guid>("_id");"""));

        yield return (
            "TORP0021",
            NotesConverter
                + Constructor(
                    """Table("t"); Id<Guid>("_id"); Field<string?>("_notes").ConvertedBy<NotesConverter, string>();"""
                )
        );

        yield return (
            "TORP0021",
            GuidConverter
                + Constructor(
                    """Table("t"); Id<Guid>("_id"); Field<Guid?>("_optionalId").ConvertedBy<GuidConverter, string>();"""
                )
        );

        yield return (
            "TORP0021",
            OrderIdSources
                + Constructor(
                    """Table("t"); Id<Guid>("_id"); Field<OrderId?>("_parentId").ConvertedBy<OrderIdConverter, Guid>();"""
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

        // Both sides annotated, with different nullability.
        yield return (
            "TORP0015",
            Constructor(
                """Table("t"); Id<Guid>("_id"); Component<Remark>("_remark", remark => remark.Field<string>("_note"));"""
            )
        );

        // Only the joined accessor name matters, and GetType is reserved.
        yield return (
            "TORP0014",
            Constructor(
                """Table("t"); Id<Guid>("_id"); Component<Tally>("_get", tally => { tally.Field<int>("_toString"); tally.Field<int>("_type"); });"""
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
                    """Table("t"); Id<Guid>("_id"); Field<string>("_notes").ConvertedBy<HiddenConverter, string>();"""
                )
        );

        yield return (
            "TORP0017",
            "protected sealed class Shielded { }"
                + Constructor("""Table("t"); Id<Guid>("_id"); Field<Shielded?>("_shielded");""")
        );

        yield return (
            "TORP0017",
            HiddenType
                + Constructor(
                    """Table("t"); Id<Guid>("_id"); Field<System.Collections.Generic.List<Hidden>?>("_hidden");"""
                )
        );

        yield return (
            "TORP0017",
            HiddenType
                + Constructor("""Table("t"); Id<Guid>("_id"); Field<Hidden[]?>("_hidden");""")
        );

        yield return (
            "TORP0017",
            HiddenComponent
                + Constructor(
                    """Table("t"); Id<Guid>("_id"); Component<HiddenAmount>("_amount", amount => amount.Field<int>("_value"));"""
                )
        );

        yield return (
            "TORP0017",
            "private static class Outer { public sealed class Inner { } }"
                + Constructor("""Table("t"); Id<Guid>("_id"); Field<Outer.Inner?>("_inner");""")
        );

        yield return ("TORP0019", Constructor("""Table(""); Id<Guid>("_id");"""));

        yield return ("TORP0019", Constructor("""Table("t"); Id<Guid>("_id").Column("");"""));

        yield return ("TORP0019", Constructor("""Table(" "); Id<Guid>("_id");"""));

        yield return ("TORP0019", Constructor("""Table("t"); Id<Guid>("_id").Column(" ");"""));

        yield return (
            "TORP0019",
            Constructor("""Table("t"); Id<Guid>("_id"); Field<int>("\t ");""")
        );

        yield return (
            "TORP0024",
            Constructor("""Table("t"); Id<Guid>("_id"); Field<Point>("_point");""")
        );

        // notnull only warns (CS8714), so a Nullable<T> provider type reaches the generator.
        yield return (
            "TORP0025",
            NullableProviderConverter
                + Constructor(
                    """Table("t"); Id<Guid>("_id"); Field<int>("_version").DeclaredOn<Entity>().ConvertedBy<VersionConverter, long?>();"""
                )
        );

        yield return (
            "TORP0024",
            Constructor("""Table("t"); Id<Guid>("_id"); Field<Point?>("_point");""")
        );

        yield return ("TORP0019", Constructor("""Table("t"); Id<Guid>("_id"); Field<int>("");"""));

        yield return (
            "TORP0019",
            Constructor(
                """Table("t"); Id<Guid>("_id"); Component<Money>("", total => total.Property(money => money.Amount));"""
            )
        );

        yield return (
            "TORP0019",
            Constructor(
                """Table("t"); Id<Guid>("_id"); Component<Money>("_total", total => total.Field<decimal>(""));"""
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
        yield return "_";
        yield return "__";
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
    public async Task ComponentNullabilityMismatchSaysSo()
    {
        var members = Constructor(
            """Table("t"); Id<Guid>("_id"); Component<Remark>("_remark", remark => remark.Field<string>("_note"));"""
        );

        await Assert
            .That(SingleMessage(members))
            .IsEqualTo(
                "Component 'Shop.Remark' has no instance field '_note' of type 'string'; the field "
                    + "is declared 'string?' and nullability must match"
            );
    }

    [Test]
    public async Task CaseCollisionMessageNamesBothMembers()
    {
        var members = Constructor(
            """Table("t"); Id<Guid>("_id"); Field<int>("_foo"); Field<int>("<foo>k__BackingField").Column("b");"""
        );

        await Assert
            .That(SingleMessage(members))
            .IsEqualTo(
                "Members 'Foo', 'foo' map to the same generated name (names are compared ignoring "
                    + "letter case)"
            );
    }

    [Test]
    public async Task EmptyNameMessageNamesTheMethod()
    {
        var members = Constructor("""Table(""); Id<Guid>("_id");""");

        await Assert
            .That(SingleMessage(members))
            .IsEqualTo("Name passed to 'Table' must not be empty or whitespace");
    }

    [Test]
    [Arguments("Mappings")]
    [Arguments("Mappings<T>")]
    public async Task ReportsNestedMappings(string container)
    {
        await AssertRejected(
            "TORP0010",
            ShopSources.PersistenceFile(
                $$"""
                public static class {{container}}
                {
                    public sealed class OrderMapping : ClassMapping<Order>
                    {
                        public OrderMapping() { Table("orders"); Id<Guid>("_id"); }
                    }
                }
                """
            )
        );

        var (run, output) = GeneratorHarness.Run(
            ShopSources.PersistenceFile(
                $$"""
                public static class {{container}}
                {
                    public sealed class OrderMapping : ClassMapping<Order>
                    {
                        public OrderMapping() { Table("orders"); Id<Guid>("_id"); }
                    }
                }
                """
            )
        );

        await Assert.That(run.GeneratedTrees).IsEmpty();

        await Assert
            .That(
                output
                    .GetDiagnostics()
                    .Where(diagnostic =>
                        diagnostic.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error
                    )
            )
            .IsEmpty();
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

    /// <summary>
    /// <c>Field&lt;&gt;</c> binds to a method over an error type: the call is refused as an unsupported
    /// statement (TORP0001) where it is written, not mapped as a field of an unknown type.
    /// </summary>
    [Test]
    public async Task RefusesAnOmittedTypeArgumentWhereItIsWritten()
    {
        const string call = "Field<>(\"_notes\")";
        var source = ShopSources.Mapping($$"""Table("orders"); Id<Guid>("_id"); {{call}};""");

        var (run, _) = GeneratorHarness.Run(source);
        var diagnostic = run.Diagnostics.Single();
        var span = diagnostic.Location.SourceSpan;

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0001");
        await Assert.That(source.Substring(span.Start, span.Length)).IsEqualTo(call);
        await Assert.That(run.GeneratedTrees).IsEmpty();
    }

    /// <summary>
    /// An omitted type argument in an argument of the chain, such as C# 14's <c>nameof(List&lt;&gt;)</c>,
    /// is not the call's own: the mapping is read and generated.
    /// </summary>
    [Test]
    public async Task AcceptsAnOmittedTypeArgumentInsideAnArgumentOfTheChain()
    {
        const string domain = """
            public sealed class Ledger
            {
                private int _id;
                private System.Collections.Generic.IList<Child> _children =
                    new System.Collections.Generic.List<Child>();
            }
            public sealed class Child { private int _id; }
            """;

        const string mapping = """
            using System.Collections.Generic;
            using Torpor.Mapping;
            public sealed class LedgerMapping : ClassMapping<Ledger>
            {
                public LedgerMapping()
                {
                    Table("ledgers");
                    Id<int>("_id");
                    OneToMany<Child>("_children").Key(nameof(List<>)).Cascade(Cascade.All | Cascade.DeleteOrphans);
                }
            }
            public sealed class ChildMapping : ClassMapping<Child>
            {
                public ChildMapping() { Table("children"); Id<int>("_id"); }
            }
            """;

        var preview = new Microsoft.CodeAnalysis.CSharp.CSharpParseOptions(
            Microsoft.CodeAnalysis.CSharp.LanguageVersion.Preview
        );

        var compilation = GeneratorHarness.CompilationWithDomainSources();
        compilation = compilation.AddSyntaxTrees(
            Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(domain, preview, "Source0.cs"),
            Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(mapping, preview, "Source1.cs")
        );

        await Assert
            .That(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error))
            .IsEmpty();

        var run = GeneratorHarness.Driver().RunGenerators(compilation).GetRunResult();

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(run.GeneratedTrees).IsNotEmpty();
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

    private static string SingleMessage(string members)
    {
        var (run, _) = GeneratorHarness.Run(ShopSources.MappingClass(members));

        return run
            .Diagnostics.Single()
            .GetMessage(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static bool IsInSourceFile(Diagnostic diagnostic) =>
        diagnostic
            .Location.GetLineSpan()
            .Path.StartsWith("Source", System.StringComparison.Ordinal);

    private static string Constructor(string body) => $$"""public OrderMapping() { {{body}} }""";
}
