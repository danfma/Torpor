using System.Collections.Generic;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Contexts.Binding;

namespace Torpor.Generators.Contexts.Queries;

/// <summary>Owns the acceptance, reading and binding policy of one query language.</summary>
/// <remarks>Strategies are stateless; the cacheable method model stores their value key, never an instance.</remarks>
internal interface IQueryKind
{
    /// <summary>Strategies are stateless; cacheable read models retain only this value key.</summary>
    string Key { get; }

    bool Recognises(AttributeData attribute);

    bool Accepts(
        IMethodSymbol method,
        MethodDeclarationSyntax syntax,
        CancellationToken cancellation
    );

    QueryMethod Read(IMethodSymbol method, MethodDeclarationSyntax syntax);

    BoundQuery Bind(
        QueryMethod method,
        ContextSelection selection,
        ContextEntity entity,
        IReadOnlyList<Forwarder> forwarders
    );
}
