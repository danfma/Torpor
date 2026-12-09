using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Torpor.Generators.Mapping.Reading;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Projections.Reading;

/// <summary>
/// Reads one reference to <c>Torpor.Sessions.Queries.Transformers.AliasToBean&lt;T&gt;</c>
/// (ADR-0006, Decision 7): a call that names a concrete, projectable class becomes a call to
/// intercept; anything else the generator cannot replace becomes a diagnostic at the reference.
/// </summary>
internal static class AliasToBeanReader
{
    private const string MethodName = "AliasToBean";

    /// <summary>
    /// A cheap syntactic filter: a generic name <c>AliasToBean&lt;X&gt;</c>, bare or qualified. The
    /// semantic check happens in <see cref="Read"/>. <c>nameof(Transformers.AliasToBean)</c> has no
    /// type argument, so it never is a candidate.
    /// </summary>
    public static bool IsCandidate(SyntaxNode node) =>
        node is GenericNameSyntax { Identifier.ValueText: MethodName, Arity: 1 };

    public static AliasToBeanUse? Read(
        GeneratorSyntaxContext context,
        CancellationToken cancellation
    )
    {
        var name = (GenericNameSyntax)context.Node;

        if (
            context.SemanticModel.GetSymbolInfo(name, cancellation).Symbol
                is not IMethodSymbol method
            || !IsAliasToBean(method)
        )
        {
            return null;
        }

        var type = method.TypeArguments[0];

        if (SourceSpan.Of(name) is not { } span)
        {
            return Rejected(
                ProjectionDiagnostics.NotInterceptable,
                null,
                TypeDisplay.Readable(type)
            );
        }

        if (InvocationOf(name) is not { } invocation)
        {
            return Rejected(ProjectionDiagnostics.NotACall, span, TypeDisplay.Readable(type));
        }

        if (ContainsTypeParameter(type))
        {
            return Rejected(
                ProjectionDiagnostics.OpenGenericType,
                span,
                TypeDisplay.Readable(type)
            );
        }

        var reading = new ProjectedTypeReader(context.SemanticModel.Compilation, span);
        var projected = reading.Read(type);

        if (projected is null)
        {
            return reading.Diagnostics.Count == 0 ? null : Use(null, reading.Diagnostics);
        }

        // Asked last: the location is only worth computing for a call that will be intercepted.
        // The compiler gives a location to a call inside an expression tree, and then rejects the
        // interceptor, so that case is recognized here.
        var location = IsInsideExpressionTree(context.SemanticModel, invocation, cancellation)
            ? null
            : context.SemanticModel.GetInterceptableLocation(invocation, cancellation);

        if (location is null)
        {
            return Rejected(
                ProjectionDiagnostics.NotInterceptable,
                span,
                TypeDisplay.Readable(type)
            );
        }

        return Use(
            new InterceptedCall(projected, location.Version, location.Data),
            reading.Diagnostics
        );
    }

    private static AliasToBeanUse Rejected(
        DiagnosticDescriptor descriptor,
        SourceSpan? span,
        string type
    ) => Use(null, [PipelineDiagnostic.OfSpan(descriptor, span, EquatableArray.From([type]))]);

    private static AliasToBeanUse Use(
        InterceptedCall? call,
        IEnumerable<PipelineDiagnostic> diagnostics
    ) => new(call, EquatableArray.From(diagnostics));

    /// <summary>Whether a method is Torpor's <c>Transformers.AliasToBean&lt;TResult&gt;()</c>.</summary>
    private static bool IsAliasToBean(IMethodSymbol method) =>
        method
            is {
                Name: MethodName,
                Arity: 1,
                IsStatic: true,
                Parameters.Length: 0,
                ContainingType:
                {
                    Name: "Transformers",
                    Arity: 0,
                    ContainingType: null,
                    ContainingNamespace:
                    {
                        Name: "Queries",
                        ContainingNamespace:
                        {
                            Name: "Sessions",
                            ContainingNamespace:
                            { Name: "Torpor", ContainingNamespace.IsGlobalNamespace: true },
                        },
                    },
                },
            };

    /// <summary>
    /// The invocation whose callee is this name, bare (<c>AliasToBean&lt;X&gt;()</c>) or as the
    /// name of a member access (<c>Transformers.AliasToBean&lt;X&gt;()</c>); null for any other
    /// reference, such as a method group converted to a delegate.
    /// </summary>
    private static InvocationExpressionSyntax? InvocationOf(GenericNameSyntax name)
    {
        var callee =
            name.Parent is MemberAccessExpressionSyntax access && access.Name == name
                ? (ExpressionSyntax)access
                : name;

        return
            callee.Parent is InvocationExpressionSyntax invocation
            && invocation.Expression == callee
            ? invocation
            : null;
    }

    /// <summary>
    /// Whether the call is part of a lambda or a query clause that becomes an
    /// <c>Expression&lt;TDelegate&gt;</c>: data, not code, so no interceptor can replace it.
    /// </summary>
    private static bool IsInsideExpressionTree(
        SemanticModel model,
        InvocationExpressionSyntax invocation,
        CancellationToken cancellation
    )
    {
        for (
            var operation = model.GetOperation(invocation, cancellation);
            operation is not null;
            operation = operation.Parent
        )
        {
            if (
                operation is IAnonymousFunctionOperation
                && IsExpressionType(operation.Parent?.Type)
            )
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsExpressionType(ITypeSymbol? type) =>
        type
            is INamedTypeSymbol
            {
                Name: "Expression",
                Arity: 1,
                ContainingNamespace:
                {
                    Name: "Expressions",
                    ContainingNamespace:
                    {
                        Name: "Linq",
                        ContainingNamespace:
                        { Name: "System", ContainingNamespace.IsGlobalNamespace: true },
                    },
                },
            };

    /// <summary>Whether a type is a type parameter or has one anywhere: <c>T</c>, <c>T[]</c>, <c>Envelope&lt;T&gt;</c>.</summary>
    private static bool ContainsTypeParameter(ITypeSymbol type) =>
        type switch
        {
            ITypeParameterSymbol => true,
            IArrayTypeSymbol array => ContainsTypeParameter(array.ElementType),
            IPointerTypeSymbol pointer => ContainsTypeParameter(pointer.PointedAtType),
            INamedTypeSymbol named => named.TypeArguments.Any(ContainsTypeParameter)
                || (named.ContainingType is { } outer && ContainsTypeParameter(outer)),
            _ => false,
        };
}
