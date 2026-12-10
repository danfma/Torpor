using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Torpor.Generators.Tests.Mapping;

// Emits IDE diagnostic ids at field identifiers without depending on IDE-only analyzer binaries.
#pragma warning disable RS1001 // Test-only analyzer, instantiated explicitly rather than discovered.
internal sealed class FieldDiagnosticAnalyzer(string id) : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
    [new(id, "Field use", "Field use", "Style", DiagnosticSeverity.Warning, true)];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(Report, SyntaxKind.VariableDeclarator);
    }

    private void Report(SyntaxNodeAnalysisContext context)
    {
        var variable = (VariableDeclaratorSyntax)context.Node;

        if (variable.Parent?.Parent is FieldDeclarationSyntax)
        {
            context.ReportDiagnostic(
                Diagnostic.Create(SupportedDiagnostics[0], variable.Identifier.GetLocation())
            );
        }
    }
}
