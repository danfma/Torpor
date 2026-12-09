using System.Threading;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Contexts.Reading;

/// <summary>The declaration shapes that cannot coexist with a sealed generated repository.</summary>
internal static class RepositoryShape
{
    public static string? ProblemOf(INamedTypeSymbol symbol, CancellationToken cancellation) =>
        symbol.IsRecord ? "it is a record"
        : !ContextClassRules.IsPartial(symbol, cancellation) ? "it is not partial"
        : symbol.IsStatic ? "it is static"
        : symbol.IsAbstract ? "it is abstract"
        : ContextClassRules.HasAPrimaryConstructor(symbol, cancellation)
            ? "it declares a primary constructor"
        : null;
}
