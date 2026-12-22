using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Torpor.Generators.Pipeline;
using Torpor.Layout;

namespace Torpor.Generators.Contexts.Reading;

/// <summary>
/// The file name of a context's generated source, unique per context whatever its name: adding
/// two files of one name throws, which removes every generated file of the compilation.
/// </summary>
internal static class ContextHintName
{
    private const string Suffix = ".Context.g.cs";

    /// <summary>
    /// The context's namespace, then the CLR names of the types it is nested in and its own,
    /// joined by <c>+</c>, then a hash of all that. A CLR name carries the arity
    /// (<c>Modules`1</c>), and <c>+</c> tells a containing type from a namespace. The hash is
    /// always there, because the readable part cannot tell every two contexts apart: file names
    /// are compared ignoring case (<c>Ledger</c>, <c>ledger</c>), and a character a file name
    /// cannot hold is replaced. A hash only when needed would take knowing the other contexts,
    /// and each context is read on its own.
    /// </summary>
    public static string Of(INamedTypeSymbol context)
    {
        var nesting = string.Join("+", Chain(context).Reverse().Select(type => type.MetadataName));

        var qualified = context.ContainingNamespace.IsGlobalNamespace
            ? nesting
            : $"{context.ContainingNamespace.ToDisplayString()}.{nesting}";

        var readable = string.Concat(
            qualified.Select(character =>
                char.IsLetterOrDigit(character) || character is '.' or '+' or '`' or '_'
                    ? character
                    : '_'
            )
        );

        return $"{readable}-{StableHash.Of(qualified):x8}{Suffix}";
    }

    /// <summary>The type and the types it is nested in, innermost first.</summary>
    private static IEnumerable<INamedTypeSymbol> Chain(INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.ContainingType)
        {
            yield return current;
        }
    }
}
