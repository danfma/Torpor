using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Mapping.Reading;

namespace Torpor.Generators.Contexts.Queries.Sql;

/// <summary>
/// The strategy for queries written as native SQL with mapped-name placeholders (ADR-0023,
/// Decision 6): a partial method that carries <c>[Sql]</c> and no other attribute but the inert
/// ones.
/// </summary>
internal sealed record SqlQueryKind : IQueryKind
{
    public string Key => "sql";

    public bool Recognises(AttributeData attribute) =>
        IsSql(attribute) || InertQueryAttributes.Contains(attribute);

    public bool Accepts(
        IMethodSymbol method,
        MethodDeclarationSyntax syntax,
        CancellationToken cancellation
    ) => method.GetAttributes().Any(IsSql) && method.GetAttributes().All(Recognises);

    public QueryMethod Read(
        IMethodSymbol method,
        MethodDeclarationSyntax syntax,
        Compilation compilation,
        CancellationToken cancellation
    )
    {
        var attribute = method.GetAttributes().First(IsSql);
        var source = SqlSourceReader.Read(attribute, method, syntax, compilation, cancellation);

        return QueryMethodReader.Read(method, syntax, Key, source);
    }

    public BoundQuery Bind(
        QueryMethod method,
        ContextSelection selection,
        ContextEntity entity,
        IReadOnlyList<Forwarder> forwarders
    ) => new SqlQueryBinder(selection, entity, forwarders).Bind(method);

    private static bool IsSql(AttributeData attribute) =>
        attribute.AttributeClass is { TypeKind: not TypeKind.Error } type
        && ClrIdentity.MetadataNameOf(type) == ContextNames.SqlAttribute;
}
