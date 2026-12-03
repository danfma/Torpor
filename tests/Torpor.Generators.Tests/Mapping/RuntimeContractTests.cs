using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>The generated code implements the ADR-0004 runtime contract.</summary>
public sealed class RuntimeContractTests
{
    private const string Contract =
        "global::Torpor.Sessions.IEntityPersistence<global::Shop.Order, global::System.Guid, OrderSnapshot>";

    /// <summary>One field per typed getter of DbDataReader, plus types that have none.</summary>
    private const string ScalarsDomain = """
        // Fields only the generated accessors touch.
        #pragma warning disable CS0169, CS0414

        using System;

        namespace Shop;

        public enum Grade : byte { Low, High }

        public sealed class Sample
        {
            private Guid _id;
            private bool _flag;
            private byte _small;
            private short _short;
            private int _count;
            private long _long;
            private float _ratio;
            private double _score;
            private decimal _price;
            private char _letter;
            private string _name = "";
            private DateTime _created;
            private DateTimeOffset _stamped;
            private Grade _grade;
            private int? _optional;
        }
        """;

    private const string ScalarsMapping = """
        using System;
        using Shop;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class SampleMapping : ClassMapping<Sample>
        {
            public SampleMapping()
            {
                Table("samples");
                Id<Guid>("_id");
                Field<bool>("_flag");
                Field<byte>("_small");
                Field<short>("_short");
                Field<int>("_count");
                Field<long>("_long");
                Field<float>("_ratio");
                Field<double>("_score");
                Field<decimal>("_price");
                Field<char>("_letter");
                Field<string>("_name");
                Field<DateTime>("_created");
                Field<DateTimeOffset>("_stamped");
                Field<Grade>("_grade");
                Field<int?>("_optional");
            }
        }
        """;

    private const string ConvertedBody = """
        Table("orders");
        Id<Guid>("_id").ConvertedBy<GuidConverter, string>();
        Property(order => order.Number);
        Field<string?>("_notes").ConvertedBy<NotesConverter, string, string>();
        """;

    private const string Converters = """
        namespace Shop.Persistence;

        public sealed class NotesConverter : Torpor.Conversion.IValueConverter<string, string>
        {
            public static string ToProvider(string value) => value;

            public static string FromProvider(string value) => value;
        }

        public sealed class GuidConverter : Torpor.Conversion.IValueConverter<System.Guid, string>
        {
            static string Torpor.Conversion.IValueConverter<System.Guid, string>.ToProvider(System.Guid value) =>
                value.ToString();

            static System.Guid Torpor.Conversion.IValueConverter<System.Guid, string>.FromProvider(string value) =>
                System.Guid.Parse(value);
        }
        """;

    [Test]
    public async Task ImplementsEveryContractMemberExplicitly()
    {
        var (run, output) = GeneratorHarness.Run(ShopSources.Mapping(ShopSources.ValidBody));
        var persistence = output.GetTypeByMetadataName("Shop.Persistence.OrderPersistence")!;
        var contract = persistence.AllInterfaces.Single();

        var explicitMembers = contract
            .GetMembers()
            .Select(persistence.FindImplementationForInterfaceMember)
            .Count(implementation => IsExplicit(implementation));

        var publicMembers = persistence
            .GetMembers()
            .Where(member => member.DeclaredAccessibility == Accessibility.Public);

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(WarningsAndErrors(output)).IsEmpty();
        await Assert.That(persistence.IsSealed).IsTrue();
        await Assert
            .That(contract.ToDisplayString())
            .StartsWith("Torpor.Sessions.IEntityPersistence<");
        await Assert.That(explicitMembers).IsEqualTo(contract.GetMembers().Length);
        await Assert.That(publicMembers).IsEmpty();

        await Assert
            .That(persistence.InstanceConstructors.Single().DeclaredAccessibility)
            .IsEqualTo(Accessibility.Private);
    }

    [Test]
    public async Task ClosesTheContractOverTheIdentifierFieldType()
    {
        var source = PersistenceSource(ShopSources.ValidBody);

        await Assert.That(source).Contains($"internal sealed class OrderPersistence : {Contract}");
        await Assert
            .That(source)
            .Contains($"static global::System.Guid {Contract}.IdOf(global::Shop.Order entity)");
        await Assert.That(source).DoesNotContain("IsDirty");
    }

    [Test]
    public async Task ReadsTheTypedSetWithTypedGettersAndEverythingElseWithGetFieldValue()
    {
        var (run, output) = RunWithDomain(ScalarsMapping, ScalarsDomain);
        var source = Generated(run, "SampleMapping.g.cs");

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(WarningsAndErrors(output)).IsEmpty();

        string[] typed =
        [
            "reader.GetGuid(0)",
            "reader.GetBoolean(1)",
            "reader.GetByte(2)",
            "reader.GetInt16(3)",
            "reader.GetInt32(4)",
            "reader.GetInt64(5)",
            "reader.GetFloat(6)",
            "reader.GetDouble(7)",
            "reader.GetDecimal(8)",
            "reader.GetChar(9)",
            "reader.GetString(10)",
            "reader.GetDateTime(11)",
            "reader.GetFieldValue<global::System.DateTimeOffset>(12)",
            "reader.GetFieldValue<global::Shop.Grade>(13)",
            "reader.IsDBNull(14) ? default(int?) : reader.GetInt32(14)",
        ];

        var missing = typed.Where(read => !source.Contains(read)).ToList();

        await Assert.That(string.Join(" | ", missing)).IsEqualTo("");
        await Assert.That(source).DoesNotContain("GetValue(");
    }

    [Test]
    public async Task BindsProviderTypesWithoutBoxing()
    {
        var (run, output) = RunWithDomain(ScalarsMapping, ScalarsDomain);
        var source = Generated(run, "SampleMapping.g.cs");

        await Assert.That(WarningsAndErrors(output)).IsEmpty();
        await Assert
            .That(source)
            .Contains("sink.Add<global::Shop.Grade>(Accessors.Grade(entity));");
        await Assert.That(source).Contains("if (Accessors.Optional(entity) is { } value14)");
        await Assert.That(source).Contains("sink.Add<int>(value14);");
        await Assert.That(source).Contains("sink.AddNull<int>();");
        await Assert.That(source).DoesNotContain("object");
    }

    [Test]
    public async Task ConvertsWritesThroughTheConverterEvenWhenImplementedExplicitly()
    {
        var (run, output) = GeneratorHarness.Run(ShopSources.Mapping(ConvertedBody), Converters);
        var source = Generated(run, "OrderMapping.g.cs");

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(WarningsAndErrors(output)).IsEmpty();

        await Assert
            .That(source)
            .Contains(
                "sink.Add<string>(ToProvider<global::Shop.Persistence.GuidConverter, global::System.Guid, string>(id));"
            );

        await Assert
            .That(source)
            .Contains(
                "sink.Add<string>(ToProvider<global::Shop.Persistence.NotesConverter, string, string>(value2));"
            );
    }

    [Test]
    public async Task GuardsNonNullableReferenceFieldsOnWrite()
    {
        var source = PersistenceSource(ShopSources.ValidBody);

        await Assert
            .That(source)
            .Contains(
                "sink.Add<string>(Accessors.Number(entity) ?? throw new global::System.InvalidOperationException("
                    + "\"Column number of orders cannot be written: auto-property Number (string) is null but not nullable\"));"
            );
    }

    [Test]
    public async Task ComparesWholeMembersAndSetsAllTheirColumns()
    {
        var source = PersistenceSource(ShopSources.ValidBody);

        await Assert.That(source).Contains("var changes = default(global::Torpor.Sql.ColumnSet);");
        await Assert.That(source).Contains("changes = changes.With(4);");
        await Assert.That(source).DoesNotContain("changes.With(0)");
    }

    [Test]
    public async Task BindsUpdateColumnsInMaskOrderThenTheKey()
    {
        var source = PersistenceSource(ShopSources.ValidBody);
        var update = source.Substring(
            source.IndexOf(".BindUpdate(", System.StringComparison.Ordinal)
        );
        var loop = update.IndexOf(
            "foreach (var ordinal in changes)",
            System.StringComparison.Ordinal
        );
        var key = update.IndexOf(
            "sink.Add<global::System.Guid>(Accessors.Id(entity));",
            System.StringComparison.Ordinal
        );

        await Assert.That(loop).IsGreaterThan(0);
        await Assert.That(key).IsGreaterThan(loop);
        await Assert.That(update).DoesNotContain("case 0:");
    }

    [Test]
    [Arguments("Guid?")]
    [Arguments("string?")]
    [Arguments("Customer")]
    public async Task RejectsIdentifierTypesTheContractCannotKeyOn(string idType)
    {
        var body = $$"""
            Table("orders");
            Id<{{idType}}>("_id");
            """;

        var (run, output) = GeneratorHarness.Run(ShopSources.Mapping(body));

        await Assert
            .That(string.Join(",", run.Diagnostics.Select(diagnostic => diagnostic.Id)))
            .IsEqualTo("TORP0022");

        await Assert.That(run.GeneratedTrees).IsEmpty();
        await Assert.That(WarningsAndErrors(output)).IsEmpty();
    }

    [Test]
    public async Task ReadsAnObliviousIdentifierAsNonNullable()
    {
        const string body = """
            Table("orders");
            Id<string>("_id");
            """;

        var (run, output) = GeneratorHarness.Run("#nullable disable\n" + ShopSources.Mapping(body));
        var source = Generated(run, "OrderMapping.g.cs");

        // TORP0020 is reported, and the key is still generated as a non-nullable TId.
        await Assert
            .That(string.Join(",", run.Diagnostics.Select(diagnostic => diagnostic.Id)))
            .IsEqualTo("TORP0020");

        await Assert.That(WarningsAndErrors(output)).IsEmpty();

        await Assert
            .That(source)
            .Contains(
                "global::Torpor.Sessions.IEntityPersistence<global::Shop.Order, string, OrderSnapshot>"
            );
    }

    [Test]
    public async Task ReportsAnEntityMappedTwiceOnEachMappingAndLeavesAddToOut()
    {
        var second = ShopSources.PersistenceFile(
            """
            public sealed class LegacyOrderMapping : ClassMapping<Order>
            {
                public LegacyOrderMapping()
                {
                    Table("legacy_orders");
                    Id<Guid>("_id");
                }
            }
            """
        );

        var (run, output) = GeneratorHarness.Run(
            ShopSources.Mapping(ShopSources.ValidBody),
            second
        );
        var registry = Generated(run, "TorporMappings.g.cs");

        var reported = run
            .Diagnostics.Select(diagnostic =>
                $"{diagnostic.Id}@{diagnostic.Location.SourceTree?.ToString().Substring(diagnostic.Location.SourceSpan.Start, diagnostic.Location.SourceSpan.Length)}"
            )
            .OrderBy(text => text, System.StringComparer.Ordinal);

        await Assert
            .That(string.Join(",", reported))
            .IsEqualTo("TORP0023@LegacyOrderMapping,TORP0023@OrderMapping");

        await Assert
            .That(run.Diagnostics[0].GetMessage(System.Globalization.CultureInfo.InvariantCulture))
            .IsEqualTo(
                "Entity 'Shop.Order' is mapped more than once in this assembly "
                    + "(Shop.Persistence.LegacyOrderMapping, Shop.Persistence.OrderMapping); "
                    + "a catalog holds one mapping per entity"
            );

        // Per-mapping code still generates and compiles; only the registry loses AddTo.
        await Assert.That(run.GeneratedTrees.Length).IsEqualTo(3);
        await Assert.That(WarningsAndErrors(output)).IsEmpty();
        await Assert.That(registry).DoesNotContain("AddTo");
        await Assert.That(registry).Contains("public static void VerifyAll()");
    }

    [Test]
    public async Task DistinctEntitiesKeepAddTo()
    {
        var (run, _) = GeneratorHarness.Run(ShopSources.Mapping(ShopSources.ValidBody));

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert
            .That(Generated(run, "TorporMappings.g.cs"))
            .Contains("public static void AddTo(");
    }

    [Test]
    public async Task ReportsTheBoxingMessageForAStructWithoutIEquatable()
    {
        const string body = """
            Table("orders");
            Id<Guid>("_id");
            Field<Point>("_point");
            """;

        var (run, _) = GeneratorHarness.Run(ShopSources.Mapping(body));
        var diagnostic = run.Diagnostics.Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0024");
        await Assert.That(run.GeneratedTrees).IsEmpty();

        await Assert
            .That(diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture))
            .IsEqualTo(
                "Field type 'Shop.Point' is a struct that does not implement IEquatable<Shop.Point>; "
                    + "dirty checking would box it"
            );
    }

    [Test]
    public async Task AcceptsEnumsPrimitivesAndNullableEquatableStructsForDirtyChecking()
    {
        // Grade is an enum, Guid and DateTimeOffset implement IEquatable, int? is Nullable of one.
        var (run, output) = RunWithDomain(ScalarsMapping, ScalarsDomain);

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(WarningsAndErrors(output)).IsEmpty();
    }

    [Test]
    public async Task ReadsAnEquatableStructIdentifierAsOneScalarColumn()
    {
        // Id<T> is a single column read as a scalar, so a struct identifier is never a component.
        const string body = """
            Table("orders");
            Id<Remark>("_remark");
            """;

        var (run, _) = GeneratorHarness.Run(ShopSources.Mapping(body));
        var source = Generated(run, "OrderMapping.g.cs");

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert
            .That(source)
            .Contains("sink.Add<global::Shop.Remark>(Accessors.Remark(entity));");
    }

    [Test]
    public async Task BindUpdateRejectsAnEmptyColumnSet()
    {
        var source = PersistenceSource(ShopSources.ValidBody);

        await Assert
            .That(source)
            .Contains("if (changes.IsEmpty)")
            .And.Contains(
                "new global::System.ArgumentException(\"An UPDATE needs at least one changed column.\", nameof(changes));"
            );
    }

    [Test]
    public async Task ReportsEntitiesThatDifferOnlyInErasedMetadataAsOne()
    {
        const string domain = """
            namespace Shop;

            public sealed class Box<T>
            {
                private System.Guid _id;
            }
            """;

        const string mappings = """
            using System;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class BoxMapping : ClassMapping<Box<string>>
            {
                public BoxMapping()
                {
                    Table("boxes");
                    Id<Guid>("_id");
                }
            }

            public sealed class NullableBoxMapping : ClassMapping<Box<string?>>
            {
                public NullableBoxMapping()
                {
                    Table("nullable_boxes");
                    Id<Guid>("_id");
                }
            }
            """;

        var (run, _) = RunWithDomain(mappings, domain);

        var reported = run
            .Diagnostics.Select(diagnostic => diagnostic.Id)
            .OrderBy(id => id, System.StringComparer.Ordinal);

        await Assert.That(string.Join(",", reported)).IsEqualTo("TORP0023,TORP0023");
        await Assert.That(Generated(run, "TorporMappings.g.cs")).DoesNotContain("AddTo");
    }

    [Test]
    public async Task LocatesDuplicateMappingsInNamespacesWithEscapedKeywords()
    {
        var second = ShopSources.PersistenceFile(
            """
            public sealed class LegacyOrderMapping : ClassMapping<Order>
            {
                public LegacyOrderMapping()
                {
                    Table("legacy_orders");
                    Id<Guid>("_id");
                }
            }
            """
        );

        var (run, _) = GeneratorHarness.Run(
            ShopSources
                .Mapping(ShopSources.ValidBody)
                .Replace("Shop.Persistence", "Shop.@internal"),
            second.Replace("Shop.Persistence", "Shop.@internal")
        );

        var locations = run
            .Diagnostics.Where(diagnostic => diagnostic.Id == "TORP0023")
            .Select(diagnostic => diagnostic.Location.IsInSource)
            .ToList();

        await Assert.That(run.GeneratedTrees.Length).IsEqualTo(3);
        await Assert.That(locations.Count).IsEqualTo(2);
        await Assert.That(locations.All(inSource => inSource)).IsTrue();
    }

    private static bool IsExplicit(ISymbol? implementation) =>
        implementation switch
        {
            IMethodSymbol method => method.ExplicitInterfaceImplementations.Length == 1,
            IPropertySymbol property => property.ExplicitInterfaceImplementations.Length == 1,
            _ => false,
        };

    private static (GeneratorDriverRunResult Run, Compilation Output) RunWithDomain(
        string mapping,
        string domain
    )
    {
        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(
                GeneratorHarness.CompilationWithDomainSources(mapping, domain),
                out var output,
                out _
            );

        return (driver.GetRunResult(), output);
    }

    private static string PersistenceSource(string body)
    {
        var (run, _) = GeneratorHarness.Run(ShopSources.Mapping(body));

        return Generated(run, "OrderMapping.g.cs");
    }

    private static string Generated(GeneratorDriverRunResult run, string fileSuffix) =>
        run
            .GeneratedTrees.Single(tree =>
                tree.FilePath.EndsWith(fileSuffix, System.StringComparison.Ordinal)
            )
            .ToString();

    private static List<string> WarningsAndErrors(Compilation output) =>
        output
            .GetDiagnostics()
            .Where(diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning)
            .Select(diagnostic => diagnostic.ToString())
            .ToList();
}
