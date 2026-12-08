using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Torpor.Generators.Tests.Contexts;

// A test-only analyzer: the compiler-extension rules about target frameworks do not apply.
#pragma warning disable RS1036, RS1041

/// <summary>
/// Reports again, as an analyzer, the diagnostics a generator run gave, so they pass through the
/// compiler's own filtering (pragmas and severities) the way csc filters a generator's report.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
internal sealed class ReportingAnalyzer(ImmutableArray<Diagnostic> diagnostics) : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
    [
        .. diagnostics
            .Select(diagnostic => diagnostic.Descriptor)
            .DistinctBy(descriptor => descriptor.Id),
    ];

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
