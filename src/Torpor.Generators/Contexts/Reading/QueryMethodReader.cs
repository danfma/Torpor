using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Mapping.Reading;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Reading;

/// <summary>
/// Reads a partial method that is a signature query into a <see cref="QueryMethod"/>: how its
/// implementation must repeat it, what its return type asks for and what its parameters are. Its
/// types are bound: the context reader leaves a method with a type the compiler refused unread.
/// </summary>
internal static class QueryMethodReader
{
    private static readonly SymbolDisplayFormat SignatureFormat = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Included,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters
            | SymbolDisplayGenericsOptions.IncludeTypeConstraints,
        memberOptions: SymbolDisplayMemberOptions.IncludeParameters
            | SymbolDisplayMemberOptions.IncludeType
            | SymbolDisplayMemberOptions.IncludeRef,
        parameterOptions: SymbolDisplayParameterOptions.IncludeType
            | SymbolDisplayParameterOptions.IncludeName
            | SymbolDisplayParameterOptions.IncludeParamsRefOut,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes
            | SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers
            | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier
    );

    private static readonly SymbolDisplayFormat ShortFormat =
        SymbolDisplayFormat.MinimallyQualifiedFormat.AddMiscellaneousOptions(
            SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier
        );

    public static QueryMethod Read(IMethodSymbol method, MethodDeclarationSyntax syntax)
    {
        var modifiers = syntax
            .Modifiers.Where(modifier => !modifier.IsKind(SyntaxKind.PartialKeyword))
            .Select(modifier => modifier.Text);

        var parameters = method.Parameters.Select(
            (parameter, index) => ParameterOf(parameter, syntax.ParameterList.Parameters[index])
        );

        return new QueryMethod(
            method.Name,
            string.Join(" ", modifiers),
            method.ToDisplayString(SignatureFormat),
            method.IsGenericMethod,
            method.RefKind != RefKind.None,
            ReturnOf(method.ReturnType, syntax.ReturnType),
            EquatableArray.From(parameters),
            SourceAnchor.Of(syntax.Identifier)
        );
    }

    private static QueryParameter ParameterOf(IParameterSymbol parameter, ParameterSyntax syntax)
    {
        var type = TypeDisplay.Qualified(parameter.Type);

        return new QueryParameter(
            parameter.Name,
            type,
            ClrIdentity.KeyOf(parameter.Type),
            TypeDisplay.Readable(parameter.Type),
            type == ContextNames.CancellationToken,
            parameter.RefKind != RefKind.None,
            parameter.Type.NullableAnnotation == NullableAnnotation.Annotated,
            SourceAnchor.Of(syntax)
        );
    }

    private static QueryReturn ReturnOf(ITypeSymbol type, TypeSyntax syntax)
    {
        var display = type.ToDisplayString(ShortFormat);
        var anchor = SourceAnchor.Of(syntax);

        if (!IsGeneric(type, ContextNames.ValueTaskNamespace, ContextNames.ValueTaskTypeName))
        {
            return new QueryReturn(ReturnShape.Unsupported, null, null, display, anchor);
        }

        var result = ((INamedTypeSymbol)type).TypeArguments[0];

        if (result.SpecialType == SpecialType.System_Int64)
        {
            return new QueryReturn(ReturnShape.Count, null, null, display, anchor);
        }

        if (result.SpecialType == SpecialType.System_Boolean)
        {
            return new QueryReturn(ReturnShape.Exists, null, null, display, anchor);
        }

        return IsGeneric(result, ContextNames.ListNamespace, ContextNames.ListTypeName)
            ? ListOf((INamedTypeSymbol)result, display, anchor)
            : SingleOf(result, display, anchor);
    }

    /// <summary>
    /// A list of rows. A nullable list (<c>IList&lt;T&gt;?</c>) or a list of nullable rows
    /// (<c>IList&lt;T?&gt;</c>) is another type than the one the session returns.
    /// </summary>
    private static QueryReturn ListOf(INamedTypeSymbol list, string display, SourceAnchor anchor)
    {
        var row = list.TypeArguments[0];

        var isNullable =
            list.NullableAnnotation == NullableAnnotation.Annotated
            || row.NullableAnnotation == NullableAnnotation.Annotated;

        return new QueryReturn(
            isNullable ? ReturnShape.Unsupported : ReturnShape.List,
            ClrIdentity.KeyOf(row),
            row.Name,
            display,
            anchor
        );
    }

    /// <summary>One row: zero or one when annotated, exactly one when not, and neither where annotations are off.</summary>
    private static QueryReturn SingleOf(ITypeSymbol row, string display, SourceAnchor anchor)
    {
        var shape = row.NullableAnnotation switch
        {
            NullableAnnotation.Annotated => ReturnShape.Optional,
            NullableAnnotation.NotAnnotated => ReturnShape.Single,
            _ => ReturnShape.Oblivious,
        };

        return new QueryReturn(shape, ClrIdentity.KeyOf(row), row.Name, display, anchor);
    }

    private static bool IsGeneric(ITypeSymbol type, string @namespace, string name) =>
        type is INamedTypeSymbol { Arity: 1 } named
        && named.Name == name
        && named.ContainingNamespace.ToDisplayString() == @namespace;
}
