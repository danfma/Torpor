using System.Collections.Generic;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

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

    /// <summary>
    /// Reads the method into its model: what every query method has, and in
    /// <see cref="QueryMethod.Source"/> what this kind reads of its own text and attribute. The
    /// compilation is the one the method was read from, for a kind that needs to see other types.
    /// </summary>
    QueryMethod Read(
        IMethodSymbol method,
        MethodDeclarationSyntax syntax,
        Compilation compilation,
        CancellationToken cancellation
    );

    BoundQuery Bind(
        QueryMethod method,
        ContextSelection selection,
        ContextEntity entity,
        IReadOnlyList<Forwarder> forwarders
    );
}
