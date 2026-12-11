using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Torpor.Generators.Contexts.Queries.Signatures;

/// <summary>The stateless strategy for queries declared by their method signature alone.</summary>
internal sealed record SignatureQueryKind : IQueryKind
{
    public string Key => "signature";

    public bool Recognises(AttributeData attribute) => InertQueryAttributes.Contains(attribute);

    public bool Accepts(
        IMethodSymbol method,
        MethodDeclarationSyntax syntax,
        CancellationToken cancellation
    ) => method.GetAttributes().All(Recognises);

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
    ) => new SignatureQueryBinder(selection, entity, forwarders).Bind(method);
}
