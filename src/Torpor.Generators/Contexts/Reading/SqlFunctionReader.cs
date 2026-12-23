using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Torpor.Generators.Contexts.Queries.Language;
using Torpor.Generators.Mapping.Reading;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Reading;

/// <summary>
/// Reads the <c>[SqlFunction]</c> attributes of a context, on any of its parts: the functions that
/// can be called, TORP0095 for each declaration that cannot, and what that one meant to declare.
/// </summary>
internal static class SqlFunctionReader
{
    public static (
        IReadOnlyList<DeclaredFunction> Functions,
        IReadOnlyList<PipelineDiagnostic> Refusals,
        IReadOnlyList<RefusedFunction> Refused
    ) Read(INamedTypeSymbol context, CancellationToken cancellation)
    {
        var functions = new List<DeclaredFunction>();
        var refusals = new List<PipelineDiagnostic>();
        var refused = new List<RefusedFunction>();

        foreach (var attribute in context.GetAttributes())
        {
            if (
                attribute.AttributeClass is not { } type
                || ClrIdentity.MetadataNameOf(type) != ContextNames.SqlFunctionAttribute
                || attribute.ApplicationSyntaxReference?.GetSyntax(cancellation) is not { } syntax
                || Declared(attribute) is not var (name, result, arguments)
            )
            {
                continue;
            }

            if (ProblemOf(name, result, arguments, functions) is { } problem)
            {
                refusals.Add(
                    PipelineDiagnostic.Of(
                        ContextDiagnostics.UnusableSqlFunction,
                        SourceAnchor.Of(syntax),
                        name,
                        context.Name,
                        problem
                    )
                );

                refused.Add(new RefusedFunction(name, arguments.Count));

                continue;
            }

            functions.Add(
                new DeclaredFunction(
                    name,
                    TypeDisplay.Qualified(result),
                    EquatableArray.From(arguments.Select(TypeDisplay.Qualified))
                )
            );
        }

        return (functions, refusals, refused);
    }

    /// <summary>The attribute's three arguments, or nothing where the source is half typed: the compiler reports that.</summary>
    private static (string, ITypeSymbol, IReadOnlyList<ITypeSymbol>)? Declared(
        AttributeData attribute
    )
    {
        var arguments = attribute.ConstructorArguments;

        if (
            arguments.Length != 3
            || arguments[0].Value is not string name
            || arguments[1] is not { Kind: TypedConstantKind.Type, Value: ITypeSymbol result }
            || arguments[2].Kind != TypedConstantKind.Array
        )
        {
            return null;
        }

        // A null array declares no argument, as an empty one does.
        var types = arguments[2].IsNull
            ? []
            : arguments[2].Values.Select(value => value.Value as ITypeSymbol).ToList();

        return
            types.All(type => type is { TypeKind: not TypeKind.Error })
            && result.TypeKind != TypeKind.Error
            ? (name, result, types!)
            : null;
    }

    private static string? ProblemOf(
        string name,
        ITypeSymbol result,
        IReadOnlyList<ITypeSymbol> arguments,
        IReadOnlyList<DeclaredFunction> declared
    )
    {
        var parts = name.Split('.');

        if (parts.Length > 2 || !parts.All(IsIdentifier))
        {
            return "the name is not an identifier or schema.identifier";
        }

        if (FunctionTable.IsBuiltInName(name))
        {
            return $"it hides the built-in '{name}'";
        }

        // schema.Contains(x) is how values.Contains(o.Member) is written, and is read as that.
        if (parts.Length == 2 && parts[1] == "Contains" && arguments.Count == 1)
        {
            return "a call of 'Contains' with one argument is read as a test of a collection's element";
        }

        var unsupported = arguments
            .Prepend(result)
            .FirstOrDefault(type => !ProviderTypes.Contains(type) || IsNullableValue(type));

        if (unsupported is not null)
        {
            return $"'{TypeDisplay.Readable(unsupported)}' is not a type [Query] can check";
        }

        return declared.Any(function =>
            function.Name == name && function.Arguments.Count == arguments.Count
        )
            ? $"it is declared twice with {arguments.Count} argument(s)"
            : null;
    }

    private static bool IsNullableValue(ITypeSymbol type) =>
        type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;

    private static bool IsIdentifier(string text) =>
        text.Length > 0
        && (char.IsLetter(text[0]) || text[0] == '_')
        && text.All(character => char.IsLetterOrDigit(character) || character == '_');
}
