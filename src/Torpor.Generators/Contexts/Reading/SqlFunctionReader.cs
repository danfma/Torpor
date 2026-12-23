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
        IReadOnlyList<RefusedFunction> Refused
    ) Read(INamedTypeSymbol context, CancellationToken cancellation)
    {
        var functions = new List<DeclaredFunction>();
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

            var types = arguments.OfType<ITypeSymbol>().ToList();

            var problem =
                name is null || result is null || types.Count < arguments.Count
                    ? "the name, the result type and each argument type must not be null"
                    : ProblemOf(name, result, types, functions);

            if (problem is not null)
            {
                var refusal = PipelineDiagnostic.Of(
                    ContextDiagnostics.UnusableSqlFunction,
                    SourceAnchor.Of(syntax),
                    name ?? "",
                    context.Name,
                    problem
                );

                refused.Add(new RefusedFunction(name ?? "", arguments.Count, refusal));

                continue;
            }

            functions.Add(
                new DeclaredFunction(
                    name!,
                    TypeDisplay.Qualified(result!),
                    EquatableArray.From(types.Select(TypeDisplay.Qualified))
                )
            );
        }

        return (functions, refused);
    }

    /// <summary>
    /// The attribute's three arguments, a null one as <see langword="null"/>, or nothing where the
    /// source is half typed: the compiler reports that.
    /// </summary>
    private static (string?, ITypeSymbol?, IReadOnlyList<ITypeSymbol?>)? Declared(
        AttributeData attribute
    )
    {
        var arguments = attribute.ConstructorArguments;

        if (
            arguments.Length != 3
            || arguments.Any(argument => argument.Kind == TypedConstantKind.Error)
        )
        {
            return null;
        }

        var result = arguments[1].Value as ITypeSymbol;

        // A null array declares no argument, as an empty one does.
        var types = arguments[2].IsNull
            ? []
            : arguments[2].Values.Select(value => value.Value as ITypeSymbol).ToList();

        return types.Append(result).Any(type => type?.TypeKind == TypeKind.Error)
            ? null
            : (arguments[0].Value as string, result, types);
    }

    private static string? ProblemOf(
        string name,
        ITypeSymbol result,
        List<ITypeSymbol> arguments,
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
