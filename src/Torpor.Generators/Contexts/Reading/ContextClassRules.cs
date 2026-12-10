using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Mapping.Reading;

namespace Torpor.Generators.Contexts.Reading;

/// <summary>
/// What keeps a class that carries <c>[Aggregate]</c> from being a session context (ADR-0023,
/// Decision 1): the generator adds a part with the base class and a constructor taking the
/// session, so the class must leave room for both. The rules are checked in the order TORP0072
/// lists them, and the first one broken speaks.
/// </summary>
internal static class ContextClassRules
{
    private static readonly Func<
        INamedTypeSymbol,
        CancellationToken,
        ContextClassProblem?
    >[] Rules =
    [
        static (symbol, _) => symbol.IsRecord ? Problem(ContextClassProblemKind.Record) : null,
        static (symbol, cancellation) =>
            IsPartial(symbol, cancellation) ? null : Problem(ContextClassProblemKind.NotPartial),
        static (symbol, _) =>
            symbol.IsFileLocal ? Problem(ContextClassProblemKind.FileLocal) : null,
        static (symbol, _) => symbol.IsStatic ? Problem(ContextClassProblemKind.Static) : null,
        static (symbol, _) =>
            symbol.TypeParameters.Length > 0 ? Problem(ContextClassProblemKind.Generic) : null,
        static (symbol, cancellation) =>
            ContainersOf(symbol).All(container => IsPartial(container, cancellation))
                ? null
                : Problem(ContextClassProblemKind.NestedInATypeThatIsNotPartial),
        static (symbol, _) =>
            ContainersOf(symbol).Any(container => container.IsFileLocal)
                ? Problem(ContextClassProblemKind.NestedInAFileLocalType)
                : null,
        static (symbol, _) =>
            AnotherBaseOf(symbol) is { } other
                ? new ContextClassProblem(
                    ContextClassProblemKind.AnotherBaseClass,
                    other.ToDisplayString(DisplayFormats.Short)
                )
                : null,
        static (symbol, cancellation) =>
            HasAPrimaryConstructor(symbol, cancellation)
                ? Problem(ContextClassProblemKind.PrimaryConstructor)
                : null,
        static (symbol, _) =>
            TakesASession(symbol)
                ? Problem(ContextClassProblemKind.ConstructorTakingTheSession)
                : null,
    ];

    /// <summary>The first rule the class breaks, or <see langword="null"/> when it can be a context.</summary>
    public static ContextClassProblem? ProblemOf(
        INamedTypeSymbol symbol,
        CancellationToken cancellation
    ) =>
        Rules
            .Select(rule => rule(symbol, cancellation))
            .FirstOrDefault(problem => problem is not null);

    /// <summary>The types a class is nested in, outermost first.</summary>
    public static List<INamedTypeSymbol> ContainersOf(INamedTypeSymbol symbol)
    {
        var containers = new List<INamedTypeSymbol>();

        for (
            var current = symbol.ContainingType;
            current is not null;
            current = current.ContainingType
        )
        {
            containers.Insert(0, current);
        }

        return containers;
    }

    private static ContextClassProblem Problem(ContextClassProblemKind kind) => new(kind);

    internal static bool IsPartial(INamedTypeSymbol type, CancellationToken cancellation) =>
        type
            .DeclaringSyntaxReferences.Select(reference => reference.GetSyntax(cancellation))
            .All(syntax =>
                syntax is TypeDeclarationSyntax declaration
                && declaration.Modifiers.Any(SyntaxKind.PartialKeyword)
            );

    /// <summary>The base class the user gave the class, unless it is the one the generator adds.</summary>
    private static INamedTypeSymbol? AnotherBaseOf(INamedTypeSymbol symbol) =>
        symbol.BaseType
            is { SpecialType: not SpecialType.System_Object, TypeKind: not TypeKind.Error } declared
        && TypeDisplay.Qualified(declared) != ContextNames.SessionContext
            ? declared
            : null;

    /// <summary>Whether a part of the class declares its parameters in its header: the generated constructor could not coexist with them.</summary>
    internal static bool HasAPrimaryConstructor(
        INamedTypeSymbol symbol,
        CancellationToken cancellation
    ) =>
        symbol
            .DeclaringSyntaxReferences.Select(reference => reference.GetSyntax(cancellation))
            .OfType<TypeDeclarationSyntax>()
            .Any(syntax => syntax.ParameterList is not null);

    /// <summary>
    /// Whether a constructor the user wrote has a parameter of the session's type, annotated as
    /// nullable or not: the CLR type is what the generated constructor would clash with.
    /// </summary>
    private static bool TakesASession(INamedTypeSymbol symbol) =>
        symbol.InstanceConstructors.Any(constructor =>
            !constructor.IsImplicitlyDeclared
            && constructor.Parameters.Any(parameter =>
                ClrIdentity.KeyOf(parameter.Type) == ContextNames.SessionIdentity
            )
        );
}
