using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Torpor.Domain.LazyLoading;

/// <summary>
/// Reports TORP0032: a <c>readonly</c> <c>LazyRef&lt;,&gt;</c> field. Its <c>Value</c> would run on a
/// defensive copy and reload on every access, a silent N+1 (ADR-0001). It lives here because only the
/// domain-side analyzer sees the private fields of the domain (ADR-0003).
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class LazyRefFieldAnalyzer : DiagnosticAnalyzer
{
    /// <summary>The id of the rule.</summary>
    public const string ReadonlyFieldId = "TORP0032";

    private const string LazyRefMetadataName = "LazyRef`2";

    private static readonly DiagnosticDescriptor ReadonlyField = new(
        ReadonlyFieldId,
        "LazyRef field is readonly",
        "Field '{0}' is a readonly LazyRef: its Value would run on a copy and reload the target on every access; declare it without readonly",
        "Torpor.Domain",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
    [ReadonlyField];

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSymbolAction(AnalyzeField, SymbolKind.Field);
    }

    private static void AnalyzeField(SymbolAnalysisContext context)
    {
        var field = (IFieldSymbol)context.Symbol;

        if (field.IsReadOnly && IsLazyRef(field.Type))
        {
            context.ReportDiagnostic(
                Diagnostic.Create(ReadonlyField, field.Locations[0], field.Name)
            );
        }
    }

    private static bool IsLazyRef(ITypeSymbol type) =>
        type
            is INamedTypeSymbol
            {
                IsValueType: true,
                Arity: 2,
                MetadataName: LazyRefMetadataName,
                ContainingNamespace.Name: LazyRefSource.NamespaceSuffix
            };
}
