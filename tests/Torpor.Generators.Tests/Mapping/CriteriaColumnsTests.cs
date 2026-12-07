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
        internal sealed class WidgetMapping : ClassMapping<Widget>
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
        await Assert.That(text).Contains("true");
        await Assert
            .That(
                string.Join(
                    "\n",
                    output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error)
                )
            )
            .IsEqualTo("");
    }

    [Test]
    public async Task InternalEntityMakesContainerInternal()
    {
        var source = Source.Replace(
            "public sealed class Widget",
            "internal sealed class Widget",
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

    [Test]
    public async Task ReportsContainerMemberCollisionAsTorp0040()
    {
        var source = Source.Replace("_name", "_widgetColumns", StringComparison.Ordinal);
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
            internal sealed class WidgetMapping : ClassMapping<Widget>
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

        string[] expressions =
        [
            "session.Query<Widget>().Where(WidgetColumns.Name.Like(\"%x%\")).Where(WidgetColumns.Rank.Eq(2)).OrderBy(WidgetColumns.Id.Desc()).Take(1).Count()",
            "WidgetColumns.Name.Eq(null)",
            "WidgetColumns.Rank.Eq(null)",
            "WidgetColumns.Id.Like(\"%x%\")",
            "session.Query<object>().Where(WidgetColumns.Id.Eq(1))",
        ];
        string[] expected = ["", "CS8625", "CS1503", "CS1061", "CS1503"];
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
}
