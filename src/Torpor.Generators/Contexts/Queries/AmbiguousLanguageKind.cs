using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Torpor.Generators.Contexts.Queries;

/// <summary>
/// The strategy for a method that names two query languages, which no language can take on its
/// own: it is implemented as a refused query (TORP0077), so the build reports that and not only
/// the compiler's missing implementation.
/// </summary>
internal sealed record AmbiguousLanguageKind : IQueryKind
{
    public string Key => "ambiguous";

    public bool Recognises(AttributeData attribute) =>
        QueryLanguages.Declares(attribute) || InertQueryAttributes.Contains(attribute);

    public bool Accepts(
        IMethodSymbol method,
        MethodDeclarationSyntax syntax,
        CancellationToken cancellation
    )
    {
        var attributes = method.GetAttributes();

        return attributes.Count(QueryLanguages.Declares) > 1 && attributes.All(Recognises);
    }

    public QueryMethod Read(
        IMethodSymbol method,
        MethodDeclarationSyntax syntax,
        Compilation compilation,
        CancellationToken cancellation
    ) => QueryMethodReader.Read(method, syntax, Key, NoQuerySource.Instance);

    public BoundQuery Bind(
        QueryMethod method,
        ContextSelection selection,
        ContextEntity entity,
        IReadOnlyList<Forwarder> forwarders
    ) =>
        BoundQuery.Refused(
            method,
            [
                new DeclarationRules(forwarders).RefusalOf(method)
                    ?? DeclarationRules.NotAQuery(method, "it has both [Query] and [Sql]"),
            ]
        );
}
