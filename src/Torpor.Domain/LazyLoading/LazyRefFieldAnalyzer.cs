using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Torpor.Layout;

namespace Torpor.Domain.LazyLoading;

/// <summary>
/// Reports TORP0032: a <c>LazyRef&lt;,&gt;</c> that is <c>readonly</c> or an auto-property. The first
/// runs <c>Value</c> on a defensive copy; the second returns a copy, whose cache is lost with it: either
/// way the target reloads on every access, a silent N+1 (ADR-0001). It lives here because only the
/// domain-side analyzer sees the private members of the domain (ADR-0003).
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class LazyRefFieldAnalyzer : DiagnosticAnalyzer
{
    /// <summary>The id of the rule.</summary>
    public const string CopiedLazyRefId = "TORP0032";

    private static readonly DiagnosticDescriptor CopiedLazyRef = new(
        CopiedLazyRefId,
        "LazyRef is readonly or an auto-property",
        "{0} '{1}' holds a LazyRef that would be used through a copy, so its Value reloads the target on every access; declare a plain field that is not readonly, and expose the target through your own property",
        "Torpor.Domain",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
    [CopiedLazyRef];

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSymbolAction(AnalyzeField, SymbolKind.Field);
        context.RegisterSymbolAction(AnalyzeProperty, SymbolKind.Property);
    }

    private static void AnalyzeField(SymbolAnalysisContext context)
    {
        var field = (IFieldSymbol)context.Symbol;

        if (field.IsReadOnly && IsLazyRef(field.Type))
        {
            Report(context, field, "Readonly field");
        }
    }

    private static void AnalyzeProperty(SymbolAnalysisContext context)
    {
        var property = (IPropertySymbol)context.Symbol;

        if (IsLazyRef(property.Type) && IsAutoProperty(property))
        {
            Report(context, property, "Auto-property");
        }
    }

    private static void Report(SymbolAnalysisContext context, ISymbol member, string kind) =>
        context.ReportDiagnostic(
            Diagnostic.Create(CopiedLazyRef, member.Locations[0], kind, member.Name)
        );

    /// <summary>
    /// An auto-property is the one whose accessors have no body: the compiler supplies them and the
    /// backing field. Read from the declaration, without scanning the members of the type.
    /// </summary>
    private static bool IsAutoProperty(IPropertySymbol property) =>
        property.DeclaringSyntaxReferences.Any(reference =>
            reference.GetSyntax()
                is PropertyDeclarationSyntax
                {
                    ExpressionBody: null,
                    AccessorList.Accessors: { Count: > 0 } accessors,
                }
            && accessors.All(accessor => accessor is { Body: null, ExpressionBody: null })
        );

    private static bool IsLazyRef(ITypeSymbol type) =>
        type
            is INamedTypeSymbol
            {
                IsValueType: true,
                Arity: LazyRefLayout.Arity,
                MetadataName: LazyRefLayout.MetadataName,
                ContainingNamespace.Name: LazyRefLayout.NamespaceName
            };
}
