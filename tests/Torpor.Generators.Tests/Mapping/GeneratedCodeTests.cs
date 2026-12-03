using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Tests.Mapping;

public sealed class GeneratedCodeTests
{
    private const string Converters = """
        namespace Shop.Persistence;

        public sealed class NotesConverter : Torpor.Mapping.Conversion.IValueConverter<string?, string>
        {
            public static string ToProvider(string? value) => value ?? "";

            public static string? FromProvider(string value) => value.Length == 0 ? null : value;
        }

        public sealed class OptionalIdConverter : Torpor.Mapping.Conversion.IValueConverter<System.Guid?, string>
        {
            public static string ToProvider(System.Guid? value) => value?.ToString() ?? "";

            public static System.Guid? FromProvider(string value) => System.Guid.TryParse(value, out var id) ? id : null;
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
            .IsEqualTo("Shop.Persistence.OrderMapping.g.cs,TorporMappings.g.cs");
    }

    [Test]
    public async Task ConvertersOfNullableFieldsCompile()
    {
        const string body = """
            Table("orders");
            Id<Guid?>("_id").ConvertedBy<OptionalIdConverter, string>();
            Field<string?>("_notes").ConvertedBy<NotesConverter, string>();
            """;

        var (run, output) = GeneratorHarness.Run(ShopSources.Mapping(body), Converters);

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(WarningsAndErrors(output)).IsEmpty();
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
        await Assert.That(source).Contains("internal static class OrderPersistence");
    }

    [Test]
    public async Task RegistersEveryMappingInTheAssemblyNamespace()
    {
        var (run, _) = GeneratorHarness.Run(ShopSources.Mapping(ShopSources.ValidBody));

        var registry = run
            .GeneratedTrees.Single(tree =>
                tree.FilePath.EndsWith("TorporMappings.g.cs", System.StringComparison.Ordinal)
            )
            .ToString();

        await Assert.That(registry).Contains("namespace Shop.Persistence;");

        await Assert
            .That(registry)
            .Contains("Verify(failures, global::Shop.Persistence.OrderPersistence.Verify);");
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

        return run
            .GeneratedTrees.Single(tree =>
                tree.FilePath.EndsWith("OrderMapping.g.cs", System.StringComparison.Ordinal)
            )
            .ToString();
    }

    private static List<string> WarningsAndErrors(Compilation output) =>
        output
            .GetDiagnostics()
            .Where(diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning)
            .Select(diagnostic => diagnostic.ToString())
            .ToList();
}
