using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;

namespace Torpor.Generators.Tests.Mapping;

public sealed class CriteriaColumnsTests
{
    private const string Source = """
        using Torpor.Mapping;
        namespace Probe;
        public sealed class Widget { private int _id; private string? _name; }
        public sealed class WidgetMapping : ClassMapping<Widget>
        {
            public WidgetMapping() { Table("widgets"); Id<int>("_id"); Field<string?>("_name"); }
        }
        """;

    [Test]
    public async Task EmitsPublicNonNullableTextColumnsUsingCachedPersistenceShape()
    {
        var compilation = GeneratorHarness.CompilationWithDomainSources(Source);

        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);

        var sources = driver.GetRunResult().Results.Single().GeneratedSources;

        await Assert
            .That(
                sources.Any(source =>
                    source.HintName.EndsWith(".Columns.g.cs", StringComparison.Ordinal)
                )
            )
            .IsTrue();

        var text = sources
            .Single(source => source.HintName.EndsWith(".Columns.g.cs", StringComparison.Ordinal))
            .SourceText.ToString();

        await Assert.That(text).Contains("public static class WidgetColumns");
        await Assert.That(text).Contains("TextColumn<global::Probe.Widget, string>");
        await Assert.That(text).Contains("WidgetPersistence.CriteriaShape");

        await Assert
            .That(text.Split('\n').Select(line => line.Trim()).ToArray())
            .Contains(
                "global::Torpor.Sessions.Queries.Criteria.TextColumn<global::Probe.Widget, string>.Generated(WidgetPersistence.CriteriaShape, 1, \"Name\", static (value, sink) => sink.Add<string>(value), static (reader, ordinal) => reader.GetString(ordinal));"
            );

        await Assert
            .That(
                string.Join(
                    "\n",
                    output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error)
                )
            )
            .IsEqualTo("");
    }

    /// <summary>ADR-0023, Decision 7: the table and the column list are mapped names, for a native query written by hand.</summary>
    [Test]
    public async Task EmitsTheTableAndTheColumnListAsMappedNames()
    {
        var driver = GeneratorHarness
            .Driver()
            .RunGenerators(GeneratorHarness.CompilationWithDomainSources(Source));

        var lines = driver
            .GetRunResult()
            .Results.Single()
            .GeneratedSources.Single(source =>
                source.HintName.EndsWith(".Columns.g.cs", StringComparison.Ordinal)
            )
            .SourceText.ToString()
            .Split('\n')
            .Select(line => line.Trim())
            .ToArray();

        await Assert
            .That(lines)
            .Contains(
                "public static global::Torpor.Sql.MappedName Table => global::Torpor.Sql.MappedName.Table(WidgetPersistence.CriteriaShape);"
            );

        await Assert
            .That(lines)
            .Contains(
                "public static global::Torpor.Sql.MappedName All() => global::Torpor.Sql.MappedName.Columns(WidgetPersistence.CriteriaShape);"
            );

        await Assert
            .That(lines)
            .Contains(
                "public static global::Torpor.Sql.MappedName All(string alias) => global::Torpor.Sql.MappedName.Columns(WidgetPersistence.CriteriaShape, alias);"
            );
    }

    [Test]
    [Arguments("_table", "Table")]
    [Arguments("_all", "All")]
    public async Task AReservedColumnMemberNamesTheGeneratedMemberAndTheWayOut(
        string field,
        string name
    )
    {
        var source = Source.Replace("_name", field, StringComparison.Ordinal);

        var driver = GeneratorHarness
            .Driver()
            .RunGenerators(GeneratorHarness.CompilationWithDomainSources(source));

        var message = driver
            .GetRunResult()
            .Diagnostics.Single(d => d.Id == "TORP0040")
            .GetMessage(System.Globalization.CultureInfo.InvariantCulture);

        await Assert
            .That(message)
            .IsEqualTo(
                $"Generated column member '{name}' for '{field}' conflicts with the generated member '{name}' of WidgetColumns; rename the member (or its mapping field) so its name is not '{name}'"
            );
    }

    /// <summary>A keyword names a component field; its column member takes the name without the <c>@</c>.</summary>
    [Test]
    public async Task AColumnOfAComponentFieldNamedAfterAKeywordIsNamedWithoutTheAt()
    {
        var source = """
            using Torpor.Mapping;
            namespace Probe;
            public readonly record struct Grade(string @class);
            public sealed class Widget { private int _id; private Grade _grade; }
            public sealed class WidgetMapping : ClassMapping<Widget>
            {
                public WidgetMapping()
                {
                    Table("widgets"); Id<int>("_id");
                    Component<Grade>("_grade", grade => grade.Property(value => value.@class));
                }
            }
            """;

        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(
                GeneratorHarness.CompilationWithDomainSources(source),
                out var output,
                out _
            );

        var text = driver
            .GetRunResult()
            .Results.Single()
            .GeneratedSources.Single(generated =>
                generated.HintName.EndsWith(".Columns.g.cs", StringComparison.Ordinal)
            )
            .SourceText.ToString();

        await Assert
            .That(output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error))
            .IsEmpty();

        await Assert.That(text).Contains("GradeClass =");
        await Assert.That(text).Contains(", \"GradeClass\", ");
    }

    [Test]
    public async Task InternalEntityMakesContainerInternal()
    {
        var source = Source
            .Replace(
                "public sealed class Widget",
                "internal sealed class Widget",
                StringComparison.Ordinal
            )
            .Replace(
                "public sealed class WidgetMapping",
                "internal sealed class WidgetMapping",
                StringComparison.Ordinal
            );

        var driver = GeneratorHarness
            .Driver()
            .RunGenerators(GeneratorHarness.CompilationWithDomainSources(source));

        var text = string.Join(
            "\n",
            driver
                .GetRunResult()
                .Results.Single()
                .GeneratedSources.Select(s => s.SourceText.ToString())
        );

        await Assert.That(text).Contains("internal static class WidgetColumns");
    }

    [Test]
    [Arguments("Column")]
    [Arguments("TextColumn")]
    public async Task DescriptorsHaveNoExternalConstructor(string descriptor)
    {
        var compilation = GeneratorHarness.CompilationWithDomainSources(
            $$"""
            using Torpor.Sql;
            using Torpor.Sessions.Queries.Criteria;
            public static class Forged
            {
                public static {{descriptor}}<object, string> Create(EntityShape shape) => new(shape, 0, static (value, sink) => sink.Add(value));
            }
            """
        );

        var errors = compilation
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();

        // Roslyn omits private constructors from imported metadata (CS1729), but retains
        // the private-protected constructor as inaccessible (CS0122).
        await Assert.That(errors.Any(error => error.Id is "CS0122" or "CS1729")).IsTrue();
    }

    [Test]
    public async Task ColumnHasNoExternalSubclassSeam()
    {
        var compilation = GeneratorHarness.CompilationWithDomainSources(
            """
            using Torpor.Sql;
            using Torpor.Sessions.Queries.Criteria;
            public class Forged : Column<object, string>
            {
                public Forged(EntityShape shape) : base(shape, 0, "Name", static (value, sink) => sink.Add(value), static (reader, ordinal) => reader.GetString(ordinal)) { }
            }
            """
        );

        await Assert.That(compilation.GetDiagnostics().Any(d => d.Id == "CS0122")).IsTrue();
    }

    [Test]
    public async Task DescriptorDoesNotExposeUnusedNullability()
    {
        var compilation = GeneratorHarness.CompilationWithDomainSources("class Probe { }");

        var column = compilation.GetTypeByMetadataName(
            "Torpor.Sessions.Queries.Criteria.Column`2"
        )!;

        await Assert.That(column.GetMembers("Nullable").Length).IsEqualTo(0);
    }

    [Test]
    public async Task ReportsColumnsTypeCollisionAsTorp0012()
    {
        var driver = GeneratorHarness
            .Driver()
            .RunGenerators(
                GeneratorHarness.CompilationWithDomainSources(
                    Source + "\ninternal class WidgetColumns {}"
                )
            );

        await Assert.That(driver.GetRunResult().Diagnostics.Any(d => d.Id == "TORP0012")).IsTrue();
    }

    /// <summary>A member named after a converter helper, without its underscores, collides with nothing.</summary>
    [Test]
    [Arguments("_fromProvider")]
    [Arguments("_toProvider")]
    public async Task AMemberNamedAfterAConversionHelperStillCompiles(string field)
    {
        var source = Source.Replace("_name", field, StringComparison.Ordinal);

        GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(
                GeneratorHarness.CompilationWithDomainSources(source),
                out var output,
                out _
            );

        var errors = output
            .GetDiagnostics()
            .Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error);

        await Assert.That(string.Join("; ", errors)).IsEqualTo("");
    }

    [Test]
    [Arguments("_widgetColumns")]
    [Arguments("_table")]
    [Arguments("_all")]
    public async Task ReportsContainerMemberCollisionAsTorp0040(string field)
    {
        var source = Source.Replace("_name", field, StringComparison.Ordinal);

        var driver = GeneratorHarness
            .Driver()
            .RunGenerators(GeneratorHarness.CompilationWithDomainSources(source));

        await Assert.That(driver.GetRunResult().Diagnostics.Any(d => d.Id == "TORP0040")).IsTrue();
    }

    /// <summary>A field mapped by the backing-field name of a property keeps its underscores.</summary>
    [Test]
    [Arguments("__FromProvider")]
    [Arguments("__ToProvider")]
    public async Task AMemberWhoseNameIsAConversionHelperIsTorp0040(string name)
    {
        var source = Source
            .Replace(
                "private string? _name;",
                $"public string? {name} {{ get; set; }}",
                StringComparison.Ordinal
            )
            .Replace(
                "Field<string?>(\"_name\")",
                $"Field<string?>(\"<{name}>k__BackingField\")",
                StringComparison.Ordinal
            );

        var driver = GeneratorHarness
            .Driver()
            .RunGenerators(GeneratorHarness.CompilationWithDomainSources(source));

        await Assert.That(driver.GetRunResult().Diagnostics.Any(d => d.Id == "TORP0040")).IsTrue();
    }

    [Test]
    public async Task CrossAssemblyConsumerAcceptsTypedQueriesAndRejectsNullWrongEntityAndNonTextLike()
    {
        var domain = GeneratorHarness.CompileReferenceAssembly(
            """
            namespace Probe;
            public sealed class Widget { private int _id; private string? _name; private int? _rank; }
            """
        );

        var mapping = """
            using Torpor.Mapping;
            using Probe;
            namespace Probe.Persistence;
            public sealed class WidgetMapping : ClassMapping<Widget>
            {
                public WidgetMapping() { Table("widgets"); Id<int>("_id"); Field<string?>("_name"); Field<int?>("_rank"); }
            }
            """;

        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(
                GeneratorHarness.CompilationAgainst(domain, mapping),
                out var persistence,
                out _
            );

        await Assert.That(driver.GetRunResult().Diagnostics).IsEmpty();

        var reference = MetadataReference.CreateFromImage(
            GeneratorHarness.Emit(
                persistence,
                new EmitOptions(metadataOnly: true, includePrivateMembers: false)
            )
        );

        var expressions = (string[])
            [
                "session.Query<Widget>().Where(WidgetColumns.Name.Like(\"%x%\")).Where(WidgetColumns.Rank.Eq(2)).OrderBy(WidgetColumns.Id.Desc()).Take(1).Count()",
                "WidgetColumns.Name.Eq(null)",
                "WidgetColumns.Rank.Eq(null)",
                "WidgetColumns.Id.Like(\"%x%\")",
                "session.Query<object>().Where(WidgetColumns.Id.Eq(1))",
            ];

        var expected = new[] { "", "CS8625", "CS1503", "CS1061", "CS1503" };

        for (var i = 0; i < expressions.Length; i++)
        {
            var consumer = GeneratorHarness
                .CompilationWithDomainSources(
                    $$"""
                    using Probe;
                    using Probe.Persistence;
                    using Torpor.Sessions;
                    public static class Consumer
                    {
                        public static void Run(ISession session) { _ = {{expressions[i]}}; }
                    }
                    """
                )
                .WithAssemblyName("Consumer")
                .AddReferences(domain, reference);

            consumer = consumer.WithOptions(
                consumer.Options.WithGeneralDiagnosticOption(ReportDiagnostic.Error)
            );

            var errors = string.Join(
                ",",
                consumer
                    .GetDiagnostics()
                    .Where(d => d.Severity == DiagnosticSeverity.Error)
                    .Select(d => d.Id)
            );

            await Assert.That(errors).IsEqualTo(expected[i]);
        }
    }

    [Test]
    public async Task NullableStringIdentifierReferenceExposesPublicTextDescriptor()
    {
        var domain = GeneratorHarness.CompileReferenceAssembly(
            """
            using System;
            using Shop.Kernel;
            namespace Probe;
            public sealed class Customer { private string _id; }
            public sealed class Order { private Guid _id; private Reference<Customer, string> _customer; }
            """
        );

        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(
                GeneratorHarness.CompilationAgainst(
                    domain,
                    """
                    using System;
                    using Probe;
                    using Torpor.Mapping;
                    namespace Probe.Persistence;
                    public sealed class CustomerMapping : ClassMapping<Customer>
                    {
                        public CustomerMapping() { Table("customers"); Id<string>("_id"); }
                    }
                    public sealed class OrderMapping : ClassMapping<Order>
                    {
                        public OrderMapping() { Table("orders"); Id<Guid>("_id"); ManyToOne<Customer?, string>("_customer").Column("owner"); }
                    }
                    """
                ),
                out var output,
                out _
            );

        var text = driver
            .GetRunResult()
            .Results.Single()
            .GeneratedSources.Single(source =>
                source.HintName.EndsWith("OrderMapping.Columns.g.cs", StringComparison.Ordinal)
            )
            .SourceText.ToString();

        await Assert.That(driver.GetRunResult().Diagnostics).IsEmpty();

        await Assert
            .That(output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error))
            .IsEmpty();

        await Assert.That(text).Contains("public static class OrderColumns");
        await Assert.That(text).Contains("TextColumn<global::Probe.Order, string> CustomerId");
        await Assert.That(text).Contains(".Generated(OrderPersistence.CriteriaShape, 1,");
        await Assert.That(text).DoesNotContain("string?");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ComponentAndConvertedProviderSharePhysicalOrdinalsAndVisibility(bool hidden)
    {
        var source = """
            using Torpor.Mapping;
            using Torpor.Conversion;
            namespace Probe;
            public readonly record struct Price(decimal Amount, string Currency);
            public sealed class Product { private int _id; private Price _price; private int? _rank; }
            internal sealed class TextNumbers : IValueConverter<int, string>
            {
                public static int FromProvider(string value) => int.Parse(value);
                public static string ToProvider(int value) => value.ToString();
            }
            public sealed class ProductMapping : ClassMapping<Product>
            {
                public ProductMapping()
                {
                    Table("products"); Id<int>("_id");
                    Component<Price>("_price", price => { price.Property(p => p.Amount); price.Property(p => p.Currency); });
                    Field<int?>("_rank").ConvertedBy<TextNumbers, int, string>().Column("position");
                }
            }
            """;

        if (hidden)
        {
            source = source.Replace(
                "public readonly record struct Price",
                "internal readonly record struct Price",
                StringComparison.Ordinal
            );
        }

        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(
                GeneratorHarness.CompilationWithDomainSources(source),
                out var output,
                out _
            );

        var text = driver
            .GetRunResult()
            .Results.Single()
            .GeneratedSources.Single(s =>
                s.HintName.EndsWith(".Columns.g.cs", StringComparison.Ordinal)
            )
            .SourceText.ToString();

        await Assert.That(driver.GetRunResult().Diagnostics).IsEmpty();

        await Assert
            .That(output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error))
            .IsEmpty();
        // Only exposed leaf types determine visibility, not the internal component or converter.
        await Assert.That(text).Contains("public static class ProductColumns");
        await Assert.That(text).Contains("Column<global::Probe.Product, decimal> PriceAmount");
        await Assert.That(text).Contains(".Generated(ProductPersistence.CriteriaShape, 1,");
        await Assert.That(text).Contains("TextColumn<global::Probe.Product, string> PriceCurrency");
        await Assert.That(text).Contains(".Generated(ProductPersistence.CriteriaShape, 2,");
        await Assert.That(text).Contains("TextColumn<global::Probe.Product, int> Rank");
        await Assert.That(text).Contains(".Generated(ProductPersistence.CriteriaShape, 3,");
        await Assert.That(text).DoesNotContain(" Price =");
    }
}
