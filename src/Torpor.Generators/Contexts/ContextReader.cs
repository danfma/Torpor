using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Mapping.Reading;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts;

/// <summary>
/// Reads a class marked with <c>[Aggregate]</c> into a <see cref="ContextDeclaration"/>. Runs on
/// every compilation change (it reads semantic information of other declarations, the nested
/// repositories), and the pipeline caches its value-equal result.
/// </summary>
internal static class ContextReader
{
    public const string AggregateAttribute = "Torpor.Contexts.AggregateAttribute";

    private const string QueryAttribute = "Torpor.Contexts.QueryAttribute";
    private const string SqlFunctionAttribute = "Torpor.Contexts.SqlFunctionAttribute";
    private const string SqlAttribute = "Torpor.Contexts.SqlAttribute";

    private static readonly SymbolDisplayFormat TypeFormat =
        SymbolDisplayFormat.FullyQualifiedFormat.AddMiscellaneousOptions(
            SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier
        );

    public static ContextDeclaration? Read(
        GeneratorAttributeSyntaxContext source,
        CancellationToken cancellationToken
    )
    {
        if (source.TargetSymbol is not INamedTypeSymbol context)
        {
            return null;
        }

        var repositories = source
            .Attributes.Where(attribute => attribute.ConstructorArguments.Length == 1)
            .Select(attribute => RepositoryOf(context, attribute, cancellationToken))
            .Where(repository => repository is not null)
            .Select(repository => repository!);

        return new ContextDeclaration(
            context.ContainingNamespace.IsGlobalNamespace
                ? null
                : context.ContainingNamespace.ToDisplayString(),
            context.Name,
            SyntaxFacts.GetText(context.DeclaredAccessibility),
            SourceSpan.Of(((ClassDeclarationSyntax)source.TargetNode).Identifier),
            EquatableArray.From(repositories),
            EquatableArray.From(FunctionsOf(context))
        );
    }

    /// <summary>The <c>[SqlFunction(name, returns, parameters…)]</c> declarations of the context.</summary>
    private static IEnumerable<DeclaredFunction> FunctionsOf(INamedTypeSymbol context) =>
        context
            .GetAttributes()
            .Where(attribute =>
                attribute.AttributeClass?.ToDisplayString() == SqlFunctionAttribute
                && attribute.ConstructorArguments.Length == 3
            )
            .Select(attribute => new DeclaredFunction(
                attribute.ConstructorArguments[0].Value as string ?? "",
                TypeName(attribute.ConstructorArguments[1].Value),
                EquatableArray.From(
                    attribute.ConstructorArguments[2].Values.Select(value => TypeName(value.Value))
                )
            ));

    private static string TypeName(object? type) =>
        type is ITypeSymbol symbol
            ? symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)
            : "?";

    private static RepositoryDeclaration? RepositoryOf(
        INamedTypeSymbol context,
        AttributeData attribute,
        CancellationToken cancellationToken
    )
    {
        if (attribute.ConstructorArguments[0].Value is not INamedTypeSymbol entity)
        {
            return null;
        }

        var className = entity.Name + "Repository";
        var declared = context.GetTypeMembers(className).FirstOrDefault();

        var methods = declared is null
            ? []
            : declared
                .GetMembers()
                .OfType<IMethodSymbol>()
                .Where(method => method.IsPartialDefinition)
                .Select(method => MethodOf(method, cancellationToken))
                .Where(method => method is not null)
                .Select(method => method!);

        var syntax = attribute.ApplicationSyntaxReference?.GetSyntax(cancellationToken);

        return new RepositoryDeclaration(
            ClrIdentity.KeyOf(entity),
            entity.ToDisplayString(),
            className,
            PluralOf(entity.Name),
            declared is not null,
            syntax is null ? null : SourceSpan.Of(syntax),
            EquatableArray.From(methods)
        );
    }

    private static RepositoryMethod? MethodOf(
        IMethodSymbol method,
        CancellationToken cancellationToken
    )
    {
        if (
            method.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(cancellationToken)
            is not MethodDeclarationSyntax syntax
        )
        {
            return null;
        }

        var query = method
            .GetAttributes()
            .Select(attribute => (Attribute: attribute, Kind: KindOf(attribute)))
            .FirstOrDefault(pair => pair.Kind is not null);

        var kind = query.Kind ?? QueryKind.Signature;
        var text = query.Attribute?.ConstructorArguments.FirstOrDefault().Value as string;

        var argument = query.Attribute?.ApplicationSyntaxReference?.GetSyntax(cancellationToken)
            is AttributeSyntax { ArgumentList.Arguments.Count: > 0 } attributeSyntax
            ? attributeSyntax.ArgumentList.Arguments[0].Expression
            : null;

        var (shape, resultType, resultIdentity) = ResultOf(method.ReturnType);

        var parameters = method.Parameters.Select(parameter => new MethodParameter(
            parameter.Name,
            parameter
                .Type.WithNullableAnnotation(NullableAnnotation.NotAnnotated)
                .ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            parameter.Type.ToDisplayString(),
            parameter.NullableAnnotation == NullableAnnotation.Annotated
                || parameter.Type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T,
            parameter.Type.ToDisplayString() == "System.Threading.CancellationToken",
            parameter.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(cancellationToken)
                is { } node
                ? SourceSpan.Of(node)
                : null
        ));

        return new RepositoryMethod(
            method.Name,
            string.Join(" ", syntax.Modifiers.Select(modifier => modifier.Text)),
            HeaderOf(method),
            shape,
            resultType,
            resultIdentity,
            EquatableArray.From(parameters),
            kind,
            text,
            SourceSpan.Of(syntax.Identifier),
            argument is null ? null : SourceSpan.Of(argument),
            EquatableArray.From(argument is null ? [] : PiecesOf(argument))
        );
    }

    private static QueryKind? KindOf(AttributeData attribute) =>
        attribute.AttributeClass?.ToDisplayString() switch
        {
            QueryAttribute => QueryKind.Query,
            SqlAttribute => QueryKind.Sql,
            _ => null,
        };

    /// <summary>
    /// The implementing declaration's header after its modifiers: the return type and the
    /// parameters, fully qualified, without default values (an implementing part may not repeat them).
    /// </summary>
    private static string HeaderOf(IMethodSymbol method)
    {
        var parameters = string.Join(
            ", ",
            method.Parameters.Select(parameter =>
                $"{parameter.Type.ToDisplayString(TypeFormat)} @{parameter.Name}"
            )
        );

        return $"{method.ReturnType.ToDisplayString(TypeFormat)} {method.Name}({parameters})";
    }

    private static (ResultShape Shape, string Type, string? Identity) ResultOf(
        ITypeSymbol returnType
    )
    {
        if (
            returnType is not INamedTypeSymbol { IsGenericType: true } task
            || task.OriginalDefinition.ToDisplayString()
                != "System.Threading.Tasks.ValueTask<TResult>"
        )
        {
            return (ResultShape.Unsupported, returnType.ToDisplayString(), null);
        }

        var result = task.TypeArguments[0];

        return result switch
        {
            INamedTypeSymbol list
                when list.OriginalDefinition.ToDisplayString()
                    == "System.Collections.Generic.IList<T>" => (
                ResultShape.List,
                list.TypeArguments[0].ToDisplayString(),
                ClrIdentity.KeyOf(list.TypeArguments[0])
            ),
            { SpecialType: SpecialType.System_Int64 } => (ResultShape.Count, "long", null),
            { SpecialType: SpecialType.System_Boolean } => (ResultShape.Exists, "bool", null),
            { IsReferenceType: true, NullableAnnotation: NullableAnnotation.Annotated } => (
                ResultShape.Optional,
                result.ToDisplayString(),
                ClrIdentity.KeyOf(result)
            ),
            { IsReferenceType: true } => (
                ResultShape.Single,
                result.ToDisplayString(),
                ClrIdentity.KeyOf(result)
            ),
            _ => (ResultShape.Unsupported, returnType.ToDisplayString(), null),
        };
    }

    /// <summary>
    /// How the attribute argument's value maps back to the source: one piece per string literal of
    /// a literal or a <c>+</c> concatenation of literals, in value order.
    /// </summary>
    private static List<QueryPiece> PiecesOf(ExpressionSyntax argument)
    {
        var pieces = new List<QueryPiece>();
        var start = 0;

        foreach (var token in LiteralsOf(argument))
        {
            var offset = OffsetOf(token);
            var length = token.ValueText.Length;

            pieces.Add(
                offset < 0
                    ? new QueryPiece(start, length, token.SpanStart, token.Span.Length, false)
                    : new QueryPiece(start, length, token.SpanStart + offset, length, true)
            );

            start += length;
        }

        return pieces;
    }

    private static IEnumerable<SyntaxToken> LiteralsOf(ExpressionSyntax expression) =>
        expression switch
        {
            LiteralExpressionSyntax literal => [literal.Token],
            BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.AddExpression) =>
                LiteralsOf(binary.Left).Concat(LiteralsOf(binary.Right)),
            ParenthesizedExpressionSyntax parenthesized => LiteralsOf(parenthesized.Expression),
            _ => [],
        };

    /// <summary>
    /// Where the value starts in a literal token, when every character of the value is one
    /// character of the token (no escapes, single-line); -1 otherwise.
    /// </summary>
    private static int OffsetOf(SyntaxToken token)
    {
        var text = token.Text;
        var value = token.ValueText;

        if (text.StartsWith("\"\"\"", System.StringComparison.Ordinal))
        {
            var quotes = text.TakeWhile(character => character == '"').Count();
            var singleLine = text.IndexOf('\n') < 0;

            return singleLine && text.Length - (2 * quotes) == value.Length ? quotes : -1;
        }

        var opening = text.StartsWith("@", System.StringComparison.Ordinal) ? 2 : 1;

        return text.Length - opening - 1 == value.Length ? opening : -1;
    }

    /// <summary>A naive English plural for the context property; an open question (see the design document).</summary>
    private static string PluralOf(string name)
    {
        if (
            name.EndsWith("y", System.StringComparison.Ordinal)
            && name.Length > 1
            && "aeiou".IndexOf(name[name.Length - 2]) < 0
        )
        {
            return name.Substring(0, name.Length - 1) + "ies";
        }

        return
            name.EndsWith("s", System.StringComparison.Ordinal)
            || name.EndsWith("x", System.StringComparison.Ordinal)
            || name.EndsWith("ch", System.StringComparison.Ordinal)
            || name.EndsWith("sh", System.StringComparison.Ordinal)
            ? name + "es"
            : name + "s";
    }
}
