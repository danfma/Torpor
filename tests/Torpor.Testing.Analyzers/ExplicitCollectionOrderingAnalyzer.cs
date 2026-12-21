using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Torpor.Testing.Analyzers;

/// <summary>
/// Requires every TUnit <c>IsEquivalentTo</c> or <c>IsNotEquivalentTo</c> call with a
/// <c>CollectionOrdering</c> parameter to pass <c>CollectionOrdering.Matching</c> or
/// <c>CollectionOrdering.Any</c> explicitly (and rejects omitted, <c>default</c>,
/// <c>new CollectionOrdering()</c>, or literal <c>0</c> arguments).
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ExplicitCollectionOrderingAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "TORPT0001";

    private const string CollectionOrderingMetadataName =
        "TUnit.Assertions.Enums.CollectionOrdering";

    public static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        title: "Specify CollectionOrdering explicitly on IsEquivalentTo and IsNotEquivalentTo",
        messageFormat: "Pass CollectionOrdering.Matching or CollectionOrdering.Any to '{0}' so element ordering is explicit",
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
            invocation.TargetMethod.Name is not ("IsEquivalentTo" or "IsNotEquivalentTo")
            || !IsInTUnitAssertions(invocation.TargetMethod, collectionOrderingType)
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

            if (IsDefaultOrderingArgument(argument, collectionOrderingType))
            {
                context.ReportDiagnostic(
                    Diagnostic.Create(
                        Rule,
                        DiagnosticLocation(invocation),
                        invocation.TargetMethod.Name
                    )
                );
            }

            return;
        }
    }

    private static bool IsDefaultOrderingArgument(
        IArgumentOperation argument,
        INamedTypeSymbol collectionOrderingType
    )
    {
        if (argument.ArgumentKind == ArgumentKind.DefaultValue)
        {
            return true;
        }

        var value = argument.Value;

        while (
            value is IConversionOperation conversion
            && IsUnwrappableConversion(conversion, collectionOrderingType)
        )
        {
            value = conversion.Operand;
        }

        return value is IDefaultValueOperation
            || value.Syntax.IsKind(SyntaxKind.DefaultLiteralExpression)
            || (
                value is IObjectCreationOperation { Arguments.IsEmpty: true } creation
                && SymbolEqualityComparer.Default.Equals(creation.Type, collectionOrderingType)
            )
            || IsZeroLiteral(value);
    }

    private static bool IsUnwrappableConversion(
        IConversionOperation conversion,
        INamedTypeSymbol collectionOrderingType
    ) =>
        conversion.OperatorMethod is null
        && (
            conversion.IsImplicit
            || SymbolEqualityComparer.Default.Equals(conversion.Type, collectionOrderingType)
            || conversion.Type?.TypeKind == TypeKind.Enum
            || conversion.Type?.SpecialType
                is SpecialType.System_SByte
                    or SpecialType.System_Byte
                    or SpecialType.System_Int16
                    or SpecialType.System_UInt16
                    or SpecialType.System_Int32
                    or SpecialType.System_UInt32
                    or SpecialType.System_Int64
                    or SpecialType.System_UInt64
                    or SpecialType.System_IntPtr
                    or SpecialType.System_UIntPtr
                    or SpecialType.System_Char
                    or SpecialType.System_Single
                    or SpecialType.System_Double
                    or SpecialType.System_Decimal
        );

    private static bool IsZeroLiteral(IOperation operation) =>
        operation
            is ILiteralOperation
            {
                ConstantValue:
                { HasValue: true, Value: 0 or 0u or 0L or 0UL or 0f or 0d or 0m or '\0' },
            };

    private static Location DiagnosticLocation(IInvocationOperation invocation) =>
        invocation.Syntax switch
        {
            InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax memberAccess } =>
                memberAccess.Name.GetLocation(),
            InvocationExpressionSyntax
            {
                Expression: MemberBindingExpressionSyntax memberBinding,
            } => memberBinding.Name.GetLocation(),
            _ => invocation.Syntax.GetLocation(),
        };

    private static bool IsInTUnitAssertions(
        IMethodSymbol method,
        INamedTypeSymbol collectionOrderingType
    )
    {
        if (
            !SymbolEqualityComparer.Default.Equals(
                method.ContainingAssembly,
                collectionOrderingType.ContainingAssembly
            )
        )
        {
            return false;
        }

        for (
            var current = method.ContainingNamespace;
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
