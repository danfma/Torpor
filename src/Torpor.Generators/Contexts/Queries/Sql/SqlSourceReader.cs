using System;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Mapping.Reading;
using Torpor.Generators.Pipeline;
using Torpor.Generators.Projections.Reading;

namespace Torpor.Generators.Contexts.Queries.Sql;

/// <summary>
/// Reads what a <c>[Sql]</c> method holds of its own: the text of its attribute, scanned, with the
/// map from the text to the source, the refresh it asks for, and the projection its return type
/// would be read into were it a class (ADR-0023, Decisions 6 and 7). It reads source that may be
/// half typed and never throws.
/// </summary>
internal static class SqlSourceReader
{
    private const string RefreshArgument = "RefreshEntity";

    public static SqlSource Read(
        AttributeData attribute,
        IMethodSymbol method,
        MethodDeclarationSyntax syntax,
        Compilation compilation,
        CancellationToken cancellation
    )
    {
        var text =
            attribute.ConstructorArguments.Length > 0
            && attribute.ConstructorArguments[0].Value is string value
                ? value
                : "";

        var attributeSyntax = attribute.ApplicationSyntaxReference?.GetSyntax(cancellation);

        return new SqlSource(
            text,
            EquatableArray.From(SqlTemplateScanner.Scan(text)),
            MapOf(attributeSyntax as AttributeSyntax, syntax),
            RefreshOf(attribute),
            DtoOf(method, syntax, compilation)
        );
    }

    /// <summary>The map of the first positional argument; the method's own name when the attribute has none to find.</summary>
    private static SourceTextMap MapOf(AttributeSyntax? attribute, MethodDeclarationSyntax method)
    {
        var argument = attribute?.ArgumentList?.Arguments.FirstOrDefault(argument =>
            argument.NameEquals is null
        );

        return argument is null
            ? new SourceTextMap(SourceAnchor.Of(attribute ?? (SyntaxNode)method), default)
            : SourceTextMapReader.Of(argument.Expression);
    }

    /// <summary>The refresh the attribute names; none when it names none, undefined when its number is no member.</summary>
    private static SqlRefresh RefreshOf(AttributeData attribute) =>
        attribute
            .NamedArguments.Where(argument => argument.Key == RefreshArgument)
            .Select(argument =>
                argument.Value.Value is int number && Enum.IsDefined(typeof(SqlRefresh), number)
                    ? (SqlRefresh)number
                    : SqlRefresh.Undefined
            )
            .FirstOrDefault();

    /// <summary>
    /// The projection of the class the method returns rows of, which binding uses when the type
    /// turns out to be neither a mapped entity nor a scalar. A return type that names no class
    /// (nothing, a scalar, a struct) has none; every finding is moved to the return type.
    /// </summary>
    private static DtoReading DtoOf(
        IMethodSymbol method,
        MethodDeclarationSyntax syntax,
        Compilation compilation
    )
    {
        if (RowOf(method.ReturnType) is not { TypeKind: TypeKind.Class } row)
        {
            return DtoReading.None;
        }

        var anchor = SourceAnchor.Of(syntax.ReturnType);

        var reader = new ProjectedTypeReader(
            compilation,
            SourceSpan.Of(syntax.ReturnType)
                ?? new SourceSpan(syntax.SyntaxTree.FilePath, syntax.Span, default)
        );

        var type = reader.Read(row);

        return new DtoReading(
            type,
            EquatableArray.From(reader.Diagnostics.Select(diagnostic => diagnostic.At(anchor)))
        );
    }

    /// <summary>The type the rows are of: the argument of <c>ValueTask</c>, or of the <c>IList</c> inside it.</summary>
    private static ITypeSymbol? RowOf(ITypeSymbol returned)
    {
        if (returned is not INamedTypeSymbol { Arity: 1 } task)
        {
            return null;
        }

        var result = task.TypeArguments[0];

        return result is INamedTypeSymbol { Name: ContextNames.ListTypeName, Arity: 1 } list
            ? list.TypeArguments[0]
            : result;
    }
}
