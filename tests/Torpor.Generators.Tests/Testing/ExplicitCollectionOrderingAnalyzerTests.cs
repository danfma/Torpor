using System;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Torpor.Testing.Analyzers;
using TUnit.Assertions;
using TUnit.Assertions.Enums;

namespace Torpor.Generators.Tests.Testing;

public sealed class ExplicitCollectionOrderingAnalyzerTests
{
    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Latest);

    private static readonly ImmutableArray<MetadataReference> References = BuildReferences();

    [Test]
    public async Task BareIsEquivalentToReportsTorpt0001()
    {
        var diagnostics = await AnalyzeAsync(
            """
            using System.Threading.Tasks;
            using TUnit.Assertions;
            using TUnit.Assertions.Extensions;

            public static class Sample
            {
                public static async Task Run()
                {
                    await Assert.That(new[] { 1, 2 }).IsEquivalentTo([1, 2]);
                }
            }
            """
        );

        var reported = diagnostics.Where(diagnostic => diagnostic.Id == "TORPT0001").ToList();

        await Assert.That(reported).Count().IsEqualTo(1);
        await Assert.That(reported[0].Severity).IsEqualTo(DiagnosticSeverity.Warning);
        await Assert
            .That(reported[0].GetMessage(CultureInfo.InvariantCulture))
            .IsEqualTo(
                "Pass CollectionOrdering.Matching or CollectionOrdering.Any to 'IsEquivalentTo' so element ordering is explicit"
            );
    }

    [Test]
    [Arguments("CollectionOrdering.Matching")]
    [Arguments("CollectionOrdering.Any")]
    public async Task ExplicitCollectionOrderingReportsNoDiagnostic(string ordering)
    {
        var diagnostics = await AnalyzeAsync(
            $$"""
            using System.Threading.Tasks;
            using TUnit.Assertions;
            using TUnit.Assertions.Enums;
            using TUnit.Assertions.Extensions;

            public static class Sample
            {
                public static async Task Run()
                {
                    await Assert.That(new[] { 1, 2 }).IsEquivalentTo([1, 2], {{ordering}});
                }
            }
            """
        );

        await Assert.That(diagnostics).IsEmpty();
    }

    [Test]
    public async Task IsEqualToReportsNoDiagnostic()
    {
        var diagnostics = await AnalyzeAsync(
            """
            using System.Threading.Tasks;
            using TUnit.Assertions;
            using TUnit.Assertions.Extensions;

            public static class Sample
            {
                public static async Task Run()
                {
                    await Assert.That(1).IsEqualTo(1);
                }
            }
            """
        );

        await Assert.That(diagnostics).IsEmpty();
    }

    [Test]
    public async Task NonTUnitIsEquivalentToReportsNoDiagnostic()
    {
        var diagnostics = await AnalyzeAsync(
            """
            using Fake.TUnit.Assertions;
            using TUnit.Assertions.Enums;

            namespace Fake.TUnit.Assertions
            {
                public static class Extensions
                {
                    public static bool IsEquivalentTo(
                        this int[] source,
                        int[] expected,
                        CollectionOrdering ordering = CollectionOrdering.Any
                    ) => true;
                }
            }

            public static class Sample
            {
                public static bool Run() => new[] { 1, 2 }.IsEquivalentTo([1, 2]);
            }
            """
        );

        await Assert.That(diagnostics).IsEmpty();
    }

    private static async Task<ImmutableArray<Diagnostic>> AnalyzeAsync(string source)
    {
        var compilation = CSharpCompilation.Create(
            "AnalyzerTest",
            [CSharpSyntaxTree.ParseText(source, ParseOptions)],
            References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
        );

        var options = new CompilationWithAnalyzersOptions(
            new AnalyzerOptions([]),
            onAnalyzerException: null,
            concurrentAnalysis: false,
            logAnalyzerExecutionTime: false,
            reportSuppressedDiagnostics: false
        );

        var diagnostics = await compilation
            .WithAnalyzers([new ExplicitCollectionOrderingAnalyzer()], options)
            .GetAllDiagnosticsAsync();

        var compileErrors = compilation
            .GetDiagnostics()
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .ToList();

        await Assert.That(compileErrors).IsEmpty();

        return diagnostics;
    }

    private static ImmutableArray<MetadataReference> BuildReferences()
    {
        var paths = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Concat([
                typeof(Assert).Assembly.Location,
                typeof(CollectionOrdering).Assembly.Location,
            ])
            .Distinct(StringComparer.OrdinalIgnoreCase);

        return [.. paths.Select(path => MetadataReference.CreateFromFile(path))];
    }
}
