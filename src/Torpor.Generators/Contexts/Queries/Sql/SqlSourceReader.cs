using System;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Queries.Sql;

/// <summary>
/// Reads what a <c>[Sql]</c> method holds of its own: the text of its attribute, scanned, with the
/// map from the text to the source, the refresh it asks for, whether it reads its entities
/// read-only (ADR-0032, Decision 1), and the projection its return type would be read into were it
/// a class (ADR-0023, Decisions 6 and 7). It reads source that may be
/// half typed and never throws.
/// </summary>
internal static class SqlSourceReader
{
    private const string RefreshArgument = "RefreshEntity";
    private const string ReadOnlyArgument = "ReadOnly";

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
            SourceTextMapReader.OfFirstArgument(attributeSyntax as AttributeSyntax, syntax),
            RefreshOf(attribute),
            ReadOnlyOf(attribute),
            DtoReading.Of(method, syntax, compilation)
        );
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

    /// <summary>Whether the attribute sets <c>ReadOnly</c> to <see langword="true"/>; <see langword="false"/> when it names none.</summary>
    private static bool ReadOnlyOf(AttributeData attribute) =>
        attribute.NamedArguments.Any(argument =>
            argument.Key == ReadOnlyArgument && argument.Value.Value is true
        );
}
