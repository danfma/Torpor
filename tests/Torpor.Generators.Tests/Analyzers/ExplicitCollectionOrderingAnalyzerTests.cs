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

namespace Torpor.Generators.Tests.Analyzers;

public sealed class ExplicitCollectionOrderingAnalyzerTests
{
    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Latest);

    private static readonly ImmutableArray<MetadataReference> FrameworkReferences =
        BuildFrameworkReferences();

    private static readonly ImmutableArray<MetadataReference> References =
    [
        .. FrameworkReferences,
        .. new[] { typeof(Assert).Assembly.Location, typeof(CollectionOrdering).Assembly.Location }
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(path =>
                !FrameworkReferences.Any(reference =>
                    reference is PortableExecutableReference pe
                    && string.Equals(pe.FilePath, path, StringComparison.OrdinalIgnoreCase)
                )
            )
            .Select(path => MetadataReference.CreateFromFile(path)),
    ];

    [Test]
    public async Task BareIsEquivalentToReportsTorpt0001()
    {
        const string source = """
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
            """;

        var diagnostics = await AnalyzeAsync(source);

        await AssertSingleTorpt0001Async(diagnostics, source, "IsEquivalentTo");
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
    [Arguments("ordering: default")]
    [Arguments("default(TUnit.Assertions.Enums.CollectionOrdering)")]
    [Arguments("new TUnit.Assertions.Enums.CollectionOrdering()")]
    [Arguments("(TUnit.Assertions.Enums.CollectionOrdering)default")]
    [Arguments("(TUnit.Assertions.Enums.CollectionOrdering)0")]
    [Arguments("(TUnit.Assertions.Enums.CollectionOrdering)(int)0")]
    [Arguments("(TUnit.Assertions.Enums.CollectionOrdering)(byte)0")]
    [Arguments("(TUnit.Assertions.Enums.CollectionOrdering)0f")]
    [Arguments("(TUnit.Assertions.Enums.CollectionOrdering)0d")]
    [Arguments("(TUnit.Assertions.Enums.CollectionOrdering)0m")]
    [Arguments("(TUnit.Assertions.Enums.CollectionOrdering)(nint)0")]
    [Arguments("(TUnit.Assertions.Enums.CollectionOrdering)(nuint)0")]
    [Arguments("(TUnit.Assertions.Enums.CollectionOrdering)(System.DayOfWeek)0")]
    [Arguments("0")]
    public async Task DefaultCollectionOrderingReportsTorpt0001(string ordering)
    {
        var source = $$"""
            using System.Threading.Tasks;
            using TUnit.Assertions;
            using TUnit.Assertions.Extensions;

            public static class Sample
            {
                public static async Task Run()
                {
                    await Assert.That(new[] { 1, 2 }).IsEquivalentTo([1, 2], {{ordering}});
                }
            }
            """;

        var diagnostics = await AnalyzeAsync(source);

        await AssertSingleTorpt0001Async(diagnostics, source, "IsEquivalentTo");
    }

    [Test]
    [Arguments("ordering: default")]
    [Arguments("default(TUnit.Assertions.Enums.CollectionOrdering)")]
    [Arguments("new TUnit.Assertions.Enums.CollectionOrdering()")]
    [Arguments("(TUnit.Assertions.Enums.CollectionOrdering)default")]
    [Arguments("(TUnit.Assertions.Enums.CollectionOrdering)0")]
    public async Task DefaultIsNotEquivalentToReportsTorpt0001(string ordering)
    {
        var source = $$"""
            using System.Threading.Tasks;
            using TUnit.Assertions;
            using TUnit.Assertions.Extensions;

            public static class Sample
            {
                public static async Task Run()
                {
                    await Assert.That(new[] { 1, 2 }).IsNotEquivalentTo([3, 4], {{ordering}});
                }
            }
            """;

        var diagnostics = await AnalyzeAsync(source);

        await AssertSingleTorpt0001Async(diagnostics, source, "IsNotEquivalentTo");
    }

    [Test]
    public async Task BareIsNotEquivalentToReportsTorpt0001()
    {
        const string source = """
            using System.Threading.Tasks;
            using TUnit.Assertions;
            using TUnit.Assertions.Extensions;

            public static class Sample
            {
                public static async Task Run()
                {
                    await Assert.That(new[] { 1, 2 }).IsNotEquivalentTo([3, 4]);
                }
            }
            """;

        var diagnostics = await AnalyzeAsync(source);

        await AssertSingleTorpt0001Async(diagnostics, source, "IsNotEquivalentTo");
    }

    [Test]
    [Arguments("CollectionOrdering.Matching")]
    [Arguments("CollectionOrdering.Any")]
    public async Task ExplicitIsNotEquivalentToReportsNoDiagnostic(string ordering)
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
                    await Assert.That(new[] { 1, 2 }).IsNotEquivalentTo([3, 4], {{ordering}});
                }
            }
            """
        );

        await Assert.That(diagnostics).IsEmpty();
    }

    [Test]
    public async Task UserDefinedConversionToCollectionOrderingAnyReportsNoDiagnostic()
    {
        const string source = """
            using System.Threading.Tasks;
            using TUnit.Assertions;
            using TUnit.Assertions.Enums;
            using TUnit.Assertions.Extensions;

            public readonly struct ImplicitAny
            {
                public static implicit operator ImplicitAny(int _) => default;

                public static implicit operator CollectionOrdering(ImplicitAny _) =>
                    CollectionOrdering.Any;
            }

            public readonly struct ExplicitAny
            {
                public static explicit operator CollectionOrdering(ExplicitAny _) =>
                    CollectionOrdering.Any;
            }

            public static class Sample
            {
                public static async Task Run()
                {
                    await Assert.That(new[] { 1, 2 }).IsEquivalentTo([1, 2], new ImplicitAny());
                    await Assert
                        .That(new[] { 1, 2 })
                        .IsEquivalentTo([1, 2], (CollectionOrdering)(ImplicitAny)0);
                    await Assert
                        .That(new[] { 1, 2 })
                        .IsEquivalentTo([1, 2], (CollectionOrdering)new ExplicitAny());
                }
            }
            """;

        var diagnostics = await AnalyzeAsync(source);

        await Assert.That(diagnostics).IsEmpty();
    }

    [Test]
    public async Task NamedOrderingArgumentReportsOnlyForDefault()
    {
        var explicitSource = """
            using System.Threading.Tasks;
            using TUnit.Assertions;
            using TUnit.Assertions.Enums;
            using TUnit.Assertions.Extensions;

            public static class Sample
            {
                public static async Task Run()
                {
                    await Assert.That(new[] { 1, 2 }).IsEquivalentTo([1, 2], ordering: CollectionOrdering.Matching);
                }
            }
            """;

        var defaultSource = """
            using System.Threading.Tasks;
            using TUnit.Assertions;
            using TUnit.Assertions.Extensions;

            public static class Sample
            {
                public static async Task Run()
                {
                    await Assert.That(new[] { 1, 2 }).IsEquivalentTo([1, 2], ordering: default);
                }
            }
            """;

        await Assert.That(await AnalyzeAsync(explicitSource)).IsEmpty();

        await AssertSingleTorpt0001Async(
            await AnalyzeAsync(defaultSource),
            defaultSource,
            "IsEquivalentTo"
        );
    }

    [Test]
    public async Task EqualityComparerOverloadIsChecked()
    {
        var bareSource = """
            using System;
            using System.Threading.Tasks;
            using TUnit.Assertions;
            using TUnit.Assertions.Extensions;

            public static class Sample
            {
                public static async Task Run()
                {
                    await Assert.That(new[] { "a" }).IsEquivalentTo(["A"], StringComparer.OrdinalIgnoreCase);
                }
            }
            """;

        var explicitSource = """
            using System;
            using System.Threading.Tasks;
            using TUnit.Assertions;
            using TUnit.Assertions.Enums;
            using TUnit.Assertions.Extensions;

            public static class Sample
            {
                public static async Task Run()
                {
                    await Assert.That(new[] { "a" }).IsEquivalentTo(
                        ["A"],
                        StringComparer.OrdinalIgnoreCase,
                        CollectionOrdering.Matching
                    );
                }
            }
            """;

        var defaultSource = """
            using System;
            using System.Threading.Tasks;
            using TUnit.Assertions;
            using TUnit.Assertions.Extensions;

            public static class Sample
            {
                public static async Task Run()
                {
                    await Assert.That(new[] { "a" }).IsEquivalentTo(
                        ["A"],
                        StringComparer.OrdinalIgnoreCase,
                        default
                    );
                }
            }
            """;

        await AssertSingleTorpt0001Async(
            await AnalyzeAsync(bareSource),
            bareSource,
            "IsEquivalentTo"
        );

        await AssertSingleTorpt0001Async(
            await AnalyzeAsync(defaultSource),
            defaultSource,
            "IsEquivalentTo"
        );

        await Assert.That(await AnalyzeAsync(explicitSource)).IsEmpty();
    }

    [Test]
    public async Task EqualityComparerOverloadForIsNotEquivalentToIsChecked()
    {
        var bareSource = """
            using System;
            using System.Threading.Tasks;
            using TUnit.Assertions;
            using TUnit.Assertions.Extensions;

            public static class Sample
            {
                public static async Task Run()
                {
                    await Assert.That(new[] { "a" }).IsNotEquivalentTo(["B"], StringComparer.OrdinalIgnoreCase);
                }
            }
            """;

        var explicitSource = """
            using System;
            using System.Threading.Tasks;
            using TUnit.Assertions;
            using TUnit.Assertions.Enums;
            using TUnit.Assertions.Extensions;

            public static class Sample
            {
                public static async Task Run()
                {
                    await Assert.That(new[] { "a" }).IsNotEquivalentTo(
                        ["B"],
                        StringComparer.OrdinalIgnoreCase,
                        CollectionOrdering.Any
                    );
                }
            }
            """;

        var defaultSource = """
            using System;
            using System.Threading.Tasks;
            using TUnit.Assertions;
            using TUnit.Assertions.Extensions;

            public static class Sample
            {
                public static async Task Run()
                {
                    await Assert.That(new[] { "a" }).IsNotEquivalentTo(
                        ["B"],
                        StringComparer.OrdinalIgnoreCase,
                        default
                    );
                }
            }
            """;

        await AssertSingleTorpt0001Async(
            await AnalyzeAsync(bareSource),
            bareSource,
            "IsNotEquivalentTo"
        );

        await AssertSingleTorpt0001Async(
            await AnalyzeAsync(defaultSource),
            defaultSource,
            "IsNotEquivalentTo"
        );

        await Assert.That(await AnalyzeAsync(explicitSource)).IsEmpty();
    }

    [Test]
    [Arguments("System.Memory<int>")]
    [Arguments("System.ReadOnlyMemory<int>")]
    public async Task MemoryOverloadIsChecked(string memoryType)
    {
        var bareSource = $$"""
            using System.Threading.Tasks;
            using TUnit.Assertions;

            public static class Sample
            {
                public static async Task Run({{memoryType}} value)
                {
                    await Assert.That(value).IsEquivalentTo([1, 2]);
                }
            }
            """;

        var explicitSource = $$"""
            using System.Threading.Tasks;
            using TUnit.Assertions;
            using TUnit.Assertions.Enums;

            public static class Sample
            {
                public static async Task Run({{memoryType}} value)
                {
                    await Assert.That(value).IsEquivalentTo([1, 2], CollectionOrdering.Matching);
                }
            }
            """;

        await AssertSingleTorpt0001Async(
            await AnalyzeAsync(bareSource),
            bareSource,
            "IsEquivalentTo"
        );

        await Assert.That(await AnalyzeAsync(explicitSource)).IsEmpty();
    }

    [Test]
    public async Task ConditionalAccessReportsAtMethodName()
    {
        const string source = """
            using TUnit.Assertions.Core;
            using TUnit.Assertions.Extensions;

            public static class Sample
            {
                public static void Run(IAssertionSource<int[]>? source)
                {
                    _ = source?.IsEquivalentTo([1, 2]);
                }
            }
            """;

        var diagnostics = await AnalyzeAsync(source);

        await AssertSingleTorpt0001Async(diagnostics, source, "IsEquivalentTo");
    }

    [Test]
    public async Task ConditionalAccessForIsNotEquivalentToReportsAtMethodName()
    {
        var source = """
            using TUnit.Assertions.Core;
            using TUnit.Assertions.Extensions;

            public static class Sample
            {
                public static void Run(IAssertionSource<int[]>? source)
                {
                    _ = source?.IsNotEquivalentTo([3, 4]);
                }
            }
            """;

        var diagnostics = await AnalyzeAsync(source);

        await AssertSingleTorpt0001Async(diagnostics, source, "IsNotEquivalentTo");
    }

    [Test]
    public async Task StructuralIsEquivalentToReportsNoDiagnostic()
    {
        const string source = """
            using System.Threading.Tasks;
            using TUnit.Assertions;
            using TUnit.Assertions.Extensions;

            public sealed record Pair(int Left, int Right);

            public static class Sample
            {
                public static async Task Run(Pair actual, object? expected)
                {
                    await Assert.That(actual).IsEquivalentTo(expected);
                    await Assert.That(actual).IsNotEquivalentTo(expected);
                }
            }
            """;

        await Assert.That(await AnalyzeAsync(source)).IsEmpty();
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
    public async Task SameNamespaceInAnotherAssemblyReportsNoDiagnostic()
    {
        var diagnostics = await AnalyzeAsync(
            """
            using TUnit.Assertions;
            using TUnit.Assertions.Enums;

            namespace TUnit.Assertions
            {
                public static class ForeignExtensions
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

    [Test]
    public async Task CompilationWithoutTUnitAssertionsReportsNoDiagnostic()
    {
        const string source = """
            public static class Sample
            {
                public static int Run() => 42;
            }
            """;

        var diagnostics = await AnalyzeAsync(source, FrameworkReferences);

        await Assert.That(diagnostics).IsEmpty();
    }

    private static async Task AssertSingleTorpt0001Async(
        ImmutableArray<Diagnostic> diagnostics,
        string source,
        string methodName
    )
    {
        await Assert
            .That(diagnostics)
            .Count()
            .IsEqualTo(1)
            .Because(string.Join(" | ", diagnostics));

        var reported = diagnostics[0];

        await Assert.That(reported.Id).IsEqualTo("TORPT0001");
        await Assert.That(reported.Severity).IsEqualTo(DiagnosticSeverity.Warning);
        await Assert
            .That(reported.GetMessage(CultureInfo.InvariantCulture))
            .IsEqualTo(
                $"Pass CollectionOrdering.Matching or CollectionOrdering.Any to '{methodName}' so element ordering is explicit"
            );

        var span = reported.Location.SourceSpan;

        await Assert.That(source.Substring(span.Start, span.Length)).IsEqualTo(methodName);
    }

    private static Task<ImmutableArray<Diagnostic>> AnalyzeAsync(string source) =>
        AnalyzeAsync(source, References);

    private static async Task<ImmutableArray<Diagnostic>> AnalyzeAsync(
        string source,
        ImmutableArray<MetadataReference> references
    )
    {
        var compilation = CSharpCompilation.Create(
            "AnalyzerTest",
            [CSharpSyntaxTree.ParseText(source, ParseOptions)],
            references,
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable
            )
        );

        var options = new CompilationWithAnalyzersOptions(
            new AnalyzerOptions([]),
            onAnalyzerException: null,
            concurrentAnalysis: true,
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

    private static ImmutableArray<MetadataReference> BuildFrameworkReferences()
    {
        var paths = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(path =>
                !Path.GetFileName(path)
                    .StartsWith("TUnit.Assertions", StringComparison.OrdinalIgnoreCase)
            )
            .Distinct(StringComparer.OrdinalIgnoreCase);

        return [.. paths.Select(path => MetadataReference.CreateFromFile(path))];
    }
}
