using System;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using TUnit.Assertions.Enums;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// TORP0020: a column whose reference type has unknown nullability is reported, but never blocks
/// generation, so users can lower or suppress it and keep the read-as-null fallback.
/// </summary>
public sealed class ObliviousNullabilityTests
{
    private const string Id = "TORP0020";

    private const string ObliviousEntity = """
        #nullable disable
        using System;
        using Torpor.Mapping;

        namespace Legacy;

        public sealed class Ticket
        {
            private readonly Guid _id;

            public string Code { get; init; }
        }

        public sealed class TicketMapping : ClassMapping<Ticket>
        {
            public TicketMapping()
            {
                Table("tickets");
                Id<Guid>("_id");
                Property(ticket => ticket.Code);
            }
        }
        """;

    [Test]
    [Arguments("""Field<string>("_notes");""")]
    [Arguments("""Field<string>("_notes").Column("remarks");""")]
    public async Task ReportsFieldTypeArgumentWrittenWithoutNullableAnnotations(string field)
    {
        var (run, _) = GeneratorHarness.Run(ObliviousMapping(field));

        await Assert.That(ReportedIds(run)).IsEqualTo(Id);
    }

    [Test]
    public async Task ReportsIdTypeArgumentWrittenWithoutNullableAnnotations()
    {
        const string body = """
            Table("orders");
            Id<string>("_id");
            """;

        var (run, _) = GeneratorHarness.Run("#nullable disable\n" + ShopSources.Mapping(body));

        await Assert.That(ReportedIds(run)).IsEqualTo(Id);
    }

    [Test]
    public async Task ReportsPropertyOfAnEntityCompiledWithoutNullableAnnotations()
    {
        var compilation = GeneratorHarness.CompilationWithDomainSources(ObliviousEntity);
        var driver = GeneratorHarness.Driver().RunGenerators(compilation);
        var run = driver.GetRunResult();

        await Assert.That(ReportedIds(run)).IsEqualTo(Id);
        await Assert
            .That(run.GeneratedTrees.Any(tree => tree.FilePath.Contains("Ticket")))
            .IsTrue();
    }

    [Test]
    public async Task ReportsComponentColumnWhoseEffectiveTypeIsOblivious()
    {
        // The real struct field is oblivious too, so the mapping's own (oblivious) type is used.
        var (run, _) = GeneratorHarness.Run(
            ObliviousMappingOf(ComponentOf("LegacyRemark", "string"))
        );

        await Assert.That(ReportedIds(run)).IsEqualTo(Id);
    }

    [Test]
    [Arguments("Remark", "string")]
    [Arguments("StrictRemark", "string")]
    public async Task IgnoresObliviousMappingOfAComponentWithAKnownRealField(
        string component,
        string fieldType
    )
    {
        // Hydration follows the real field, which says whether NULL is allowed.
        var (run, _) = GeneratorHarness.Run(ObliviousMappingOf(ComponentOf(component, fieldType)));

        await Assert.That(ReportedIds(run)).IsEmpty();
    }

    [Test]
    [Arguments("LegacyRemark", "string")]
    [Arguments("LegacyRemark", "string?")]
    [Arguments("Remark", "string?")]
    public async Task IgnoresComponentColumnsWithAKnownEffectiveType(string component, string type)
    {
        var members = ComponentOf(component, type);
        var (run, _) = GeneratorHarness.Run(ShopSources.Mapping(members));

        await Assert.That(ReportedIds(run)).IsEmpty();
    }

    [Test]
    [Arguments("""Field<string>("_notes");""", false)]
    [Arguments("""Field<string?>("_notes");""", false)]
    [Arguments("""Field<string?>("_notes");""", true)]
    [Arguments("""Field<int>("_count");""", false)]
    [Arguments("""Field<int>("_count");""", true)]
    [Arguments("""Field<int?>("_count");""", true)]
    [Arguments("""Field<Money>("_amount");""", true)]
    public async Task IgnoresAnnotatedNotAnnotatedAndValueTypes(string field, bool disabled)
    {
        var body = $"""
            Table("orders");
            Id<Guid>("_id");
            {field}
            """;

        var prefix = disabled ? "#nullable disable\n" : "";
        var (run, _) = GeneratorHarness.Run(prefix + ShopSources.Mapping(body));

        await Assert.That(ReportedIds(run)).IsEmpty();
    }

    [Test]
    public async Task StillGeneratesCodeThatReadsNullWhenItIsTheOnlyDiagnostic()
    {
        var (run, output) = GeneratorHarness.Run(ObliviousMapping("""Field<string>("_notes");"""));

        var source = run
            .GeneratedTrees.Single(tree =>
                tree.FilePath.EndsWith("OrderMapping.g.cs", StringComparison.Ordinal)
            )
            .ToString();

        await Assert.That(ReportedIds(run)).IsEqualTo(Id);
        await Assert.That(source).Contains("reader.IsDBNull(ordinal1) ? default(string?) :");

        var problems = output
            .GetDiagnostics()
            .Where(diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning);

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task StillBlocksWhenAnotherDiagnosticAccompaniesIt()
    {
        const string body = """
            Table("orders");
            Id<Guid>("_id");
            Field<string>("_notes");
            Field<int>("_other").Column("notes");
            """;

        var (run, _) = GeneratorHarness.Run("#nullable disable\n" + ShopSources.Mapping(body));

        await Assert.That(ReportedIds(run)).IsEqualTo("TORP0006," + Id);
        await Assert.That(run.GeneratedTrees).IsEmpty();
    }

    [Test]
    public async Task ReportsAtTheDslCallInsideTheSyntaxTree()
    {
        var (run, output) = GeneratorHarness.Run(ObliviousMapping("""Field<string>("_notes");"""));
        var diagnostic = run.Diagnostics.Single();
        var tree = diagnostic.Location.SourceTree;

        await Assert.That(tree).IsNotNull();
        await Assert.That(output.SyntaxTrees.Contains(tree!)).IsTrue();

        await Assert
            .That(tree!.ToString().Substring(diagnostic.Location.SourceSpan.Start, 6))
            .IsEqualTo("Field<");

        await Assert
            .That(diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture))
            .IsEqualTo(
                "Nullability of '_notes' is unknown because nullable annotations are disabled; "
                    + "enable nullable reference types (#nullable enable) where it is declared"
            );
    }

    [Test]
    [Arguments("")]
    [Arguments("Shared.cs")]
    public async Task FallsBackToAnExternalLocationWhenTheTreePathIsAmbiguous(string path)
    {
        var compilation = GeneratorHarness.Compilation(
            ObliviousMapping("""Field<string>("_notes");"""),
            "namespace Other; public sealed class Unrelated { }"
        );

        var options = (CSharpParseOptions)compilation.SyntaxTrees.First().Options;

        var ambiguous = compilation.SyntaxTrees.Select(tree =>
            CSharpSyntaxTree.ParseText(tree.ToString(), options, path)
        );

        var run = GeneratorHarness
            .Driver()
            .RunGenerators(compilation.RemoveAllSyntaxTrees().AddSyntaxTrees(ambiguous))
            .GetRunResult();

        var diagnostic = run.Diagnostics.Single();

        await Assert.That(diagnostic.Id).IsEqualTo(Id);
        await Assert.That(diagnostic.Location).IsNotEqualTo(Location.None);
        await Assert.That(diagnostic.Location.SourceTree).IsNull();
        await Assert.That(diagnostic.Location.GetLineSpan().Path).IsEqualTo(path);
    }

    [Test]
    public async Task IsAnErrorByDefault()
    {
        var mapping = ObliviousMapping("""Field<string>("_notes");""");
        var filtered = FilteredDiagnostics(GeneratorHarness.Compilation(mapping));

        await Assert
            .That(filtered.Select(d => d.Severity))
            .IsEquivalentTo([DiagnosticSeverity.Error], CollectionOrdering.Matching);
    }

    [Test]
    public async Task IsSuppressedByAPragmaAtTheDslCall()
    {
        var mapping =
            "#pragma warning disable TORP0020\n" + ObliviousMapping("""Field<string>("_notes");""");
        var compilation = GeneratorHarness.Compilation(mapping);
        var (run, _) = GeneratorHarness.Run(mapping);

        // The generator still reports and generates; the build's own filtering drops the report.
        await Assert.That(ReportedIds(run)).IsEqualTo(Id);
        await Assert.That(run.GeneratedTrees.Any()).IsTrue();
        await Assert.That(FilteredDiagnostics(compilation)).IsEmpty();
    }

    [Test]
    public async Task IsSuppressedByAnEditorConfigSeverity()
    {
        var compilation = GeneratorHarness.Compilation(
            ObliviousMapping("""Field<string>("_notes");""")
        );

        var configured = compilation.WithOptions(
            compilation.Options.WithSyntaxTreeOptionsProvider(
                new EditorConfigTreeOptions("dotnet_diagnostic.TORP0020.severity = none")
            )
        );

        await Assert.That(FilteredDiagnostics(configured)).IsEmpty();
    }

    [Test]
    public async Task EditorConfigCanLowerTheSeverity()
    {
        var compilation = GeneratorHarness.Compilation(
            ObliviousMapping("""Field<string>("_notes");""")
        );

        var configured = compilation.WithOptions(
            compilation.Options.WithSyntaxTreeOptionsProvider(
                new EditorConfigTreeOptions("dotnet_diagnostic.TORP0020.severity = warning")
            )
        );

        await Assert
            .That(FilteredDiagnostics(configured).Select(d => d.Severity))
            .IsEquivalentTo([DiagnosticSeverity.Warning], CollectionOrdering.Matching);
    }

    /// <summary>
    /// What a build reports: the generator's diagnostics passed through the compiler's filtering
    /// (pragmas, <c>.editorconfig</c> severities) by an analyzer that re-reports them. A generator's
    /// own report goes through the same filter in csc, and the Samples build confirms it.
    /// </summary>
    private static ImmutableArray<Diagnostic> FilteredDiagnostics(CSharpCompilation compilation)
    {
        var driver = GeneratorHarness.Driver().RunGenerators(compilation);
        var reported = driver.GetRunResult().Diagnostics;

        var withAnalyzers = compilation.WithAnalyzers([new EchoAnalyzer(reported)]);

        return withAnalyzers
            .GetAllDiagnosticsAsync()
            .GetAwaiter()
            .GetResult()
            .Where(diagnostic => diagnostic.Id == Id)
            .ToImmutableArray();
    }

    private static string ReportedIds(Microsoft.CodeAnalysis.GeneratorDriverRunResult run) =>
        string.Join(
            ",",
            run.Diagnostics.Select(diagnostic => diagnostic.Id)
                .OrderBy(id => id, StringComparer.Ordinal)
        );

    private static string ObliviousMapping(string member) =>
        "#nullable disable\n"
        + ShopSources.Mapping(
            $"""
            Table("orders");
            Id<Guid>("_id");
            {member}
            """
        );

    private static string ObliviousMappingOf(string body) =>
        "#nullable disable\n" + ShopSources.Mapping(body);

    private static string ComponentOf(string component, string fieldType) => $"""
        Table("orders");
        Id<Guid>("_id");
        Component<{component}>("_remark", remark => remark.Field<{fieldType}>("_note"));
        """;

    // A test-only analyzer: the compiler-extension rules about target frameworks do not apply.
#pragma warning disable RS1036, RS1041
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    private sealed class EchoAnalyzer(ImmutableArray<Diagnostic> diagnostics) : DiagnosticAnalyzer
    {
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [.. diagnostics.Select(diagnostic => diagnostic.Descriptor).DistinctBy(d => d.Id)];

        public override void Initialize(AnalysisContext context)
        {
            context.EnableConcurrentExecution();
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);

            context.RegisterCompilationAction(compilation =>
            {
                foreach (var diagnostic in diagnostics)
                {
                    compilation.ReportDiagnostic(diagnostic);
                }
            });
        }
    }

#pragma warning restore RS1036, RS1041

    /// <summary>Applies the severities of one <c>.editorconfig</c> to every tree, as MSBuild does.</summary>
    private sealed class EditorConfigTreeOptions : SyntaxTreeOptionsProvider
    {
        private readonly ImmutableDictionary<string, ReportDiagnostic> _severities;

        public EditorConfigTreeOptions(string settings)
        {
            var config = AnalyzerConfig.Parse($"[*.cs]\n{settings}\n", "/.editorconfig");

            _severities = AnalyzerConfigSet
                .Create(ImmutableArray.Create(config))
                .GetOptionsForSourcePath("/Source0.cs")
                .TreeOptions;
        }

        public override GeneratedKind IsGenerated(
            SyntaxTree tree,
            CancellationToken cancellationToken
        ) => GeneratedKind.NotGenerated;

        public override bool TryGetDiagnosticValue(
            SyntaxTree tree,
            string diagnosticId,
            CancellationToken cancellationToken,
            out ReportDiagnostic severity
        ) => _severities.TryGetValue(diagnosticId, out severity);

        public override bool TryGetGlobalDiagnosticValue(
            string diagnosticId,
            CancellationToken cancellationToken,
            out ReportDiagnostic severity
        )
        {
            severity = default;

            return false;
        }
    }
}
