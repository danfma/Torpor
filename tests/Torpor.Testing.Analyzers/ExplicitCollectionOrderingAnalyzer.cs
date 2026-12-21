using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Torpor.Testing.Analyzers;

/// <summary>
/// Requires every TUnit <c>IsEquivalentTo</c> call with a <c>CollectionOrdering</c> parameter to
/// pass <c>CollectionOrdering.Matching</c> or <c>CollectionOrdering.Any</c> explicitly.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ExplicitCollectionOrderingAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "TORPT0001";

    private const string CollectionOrderingMetadataName =
        "TUnit.Assertions.Enums.CollectionOrdering";

    public static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        title: "Specify CollectionOrdering explicitly on IsEquivalentTo",
        messageFormat: "Pass CollectionOrdering.Matching or CollectionOrdering.Any to 'IsEquivalentTo' so element ordering is explicit",
        category: "Testing",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true
    );

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [Rule];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterCompilationStartAction(static compilationContext =>
        {
            var collectionOrderingType = compilationContext.Compilation.GetTypeByMetadataName(
                CollectionOrderingMetadataName
            );

            if (collectionOrderingType is null)
            {
                return;
            }

            compilationContext.RegisterOperationAction(
                operationContext => CheckInvocation(operationContext, collectionOrderingType),
                OperationKind.Invocation
            );
        });
    }

    private static void CheckInvocation(
        OperationAnalysisContext context,
        INamedTypeSymbol collectionOrderingType
    )
    {
        var invocation = (IInvocationOperation)context.Operation;

        if (
            invocation.TargetMethod.Name != "IsEquivalentTo"
            || !IsInTUnitAssertions(invocation.TargetMethod.ContainingNamespace)
        )
        {
            return;
        }

        foreach (var argument in invocation.Arguments)
        {
            if (
                !SymbolEqualityComparer.Default.Equals(
                    argument.Parameter?.Type,
                    collectionOrderingType
                )
            )
            {
                continue;
            }

            if (argument.ArgumentKind == ArgumentKind.DefaultValue)
            {
                context.ReportDiagnostic(Diagnostic.Create(Rule, DiagnosticLocation(invocation)));
            }

            return;
        }
    }

    private static Location DiagnosticLocation(IInvocationOperation invocation) =>
        invocation.Syntax
            is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax memberAccess }
            ? memberAccess.Name.GetLocation()
            : invocation.Syntax.GetLocation();

    private static bool IsInTUnitAssertions(INamespaceSymbol? containingNamespace)
    {
        for (
            var current = containingNamespace;
            current is not null && !current.IsGlobalNamespace;
            current = current.ContainingNamespace
        )
        {
            if (
                current.Name == "Assertions"
                && current.ContainingNamespace is { Name: "TUnit" } tunitNamespace
                && tunitNamespace.ContainingNamespace.IsGlobalNamespace
            )
            {
                return true;
            }
        }

        return false;
    }
}
