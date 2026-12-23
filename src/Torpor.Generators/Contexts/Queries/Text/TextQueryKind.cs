using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Contexts.Queries.Language;
using Torpor.Generators.Contexts.Queries.Translation;
using Torpor.Generators.Mapping.Reading;

namespace Torpor.Generators.Contexts.Queries.Text;

/// <summary>
/// The strategy for queries written in the text of <c>[Query]</c> (ADR-0023, Decision 8): a partial
/// method that carries it and no other attribute but the inert ones. It joins the front end that
/// reads the text to the binder, which knows nothing of text (ADR-0038, Decision 3).
/// </summary>
internal sealed record TextQueryKind : IQueryKind
{
    public string Key => "query";

    public bool Recognises(AttributeData attribute) =>
        IsQuery(attribute) || InertQueryAttributes.Contains(attribute);

    public bool Accepts(
        IMethodSymbol method,
        MethodDeclarationSyntax syntax,
        CancellationToken cancellation
    ) => method.GetAttributes().Any(IsQuery) && method.GetAttributes().All(Recognises);

    public QueryMethod Read(
        IMethodSymbol method,
        MethodDeclarationSyntax syntax,
        Compilation compilation,
        CancellationToken cancellation
    )
    {
        var attribute = method.GetAttributes().First(IsQuery);

        var text =
            attribute.ConstructorArguments.Length > 0
            && attribute.ConstructorArguments[0].Value is string value
                ? value
                : "";

        var attributeSyntax = attribute.ApplicationSyntaxReference?.GetSyntax(cancellation);

        var reading = QueryTextReader.Read(text);

        var source = new QueryTextSource(
            reading,
            SourceTextMapReader.OfFirstArgument(attributeSyntax as AttributeSyntax, syntax),
            reading is ReadQuery { Model.Selection: ConstructionSelection }
                ? DtoReading.Of(method, syntax, compilation)
                : DtoReading.None
        );

        return QueryMethodReader.Read(method, syntax, Key, source);
    }

    public BoundQuery Bind(
        QueryMethod method,
        ContextSelection selection,
        ContextEntity entity,
        IReadOnlyList<Forwarder> forwarders
    )
    {
        if (method.Source is not QueryTextSource source)
        {
            return BoundQuery.Refused(
                method,
                [DeclarationRules.NotAQuery(method, "it has no [Query] text to read")]
            );
        }

        var reading = source.Reading
            ?? NotAQueryExpression.RefusalNaming(selection.DeclarationOf(entity).PropertyName);

        return new QueryBinder(selection, entity, forwarders).Bind(
            method,
            reading,
            source.Map,
            source.Dto
        );
    }

    private static bool IsQuery(AttributeData attribute) =>
        attribute.AttributeClass is { TypeKind: not TypeKind.Error } type
        && ClrIdentity.MetadataNameOf(type) == ContextNames.QueryAttribute;
}
