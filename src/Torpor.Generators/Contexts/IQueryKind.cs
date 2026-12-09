using System.Collections.Generic;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Contexts.Binding;
using Torpor.Generators.Emission;

namespace Torpor.Generators.Contexts;

/// <summary>Owns the eligibility, binding and emission policy of one query language.</summary>
internal interface IQueryKind
{
    QueryEligibility EligibilityOf(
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

    void Write(
        CodeWriter code,
        QueryMethod method,
        QueryPlan plan,
        BoundRepository repository,
        string name
    );
}
