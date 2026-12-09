using System.Collections.Generic;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Contexts;
using Torpor.Generators.Contexts.Binding;
using Torpor.Generators.Emission;

namespace Torpor.Generators.Tests.Contexts;

internal sealed record ProbeQueryKind : IQueryKind
{
    public QueryEligibility EligibilityOf(
        IMethodSymbol method,
        MethodDeclarationSyntax syntax,
        CancellationToken cancellation
    ) => new(this, null);

    public QueryMethod Read(IMethodSymbol method, MethodDeclarationSyntax syntax) =>
        new SignatureQueryKind().Read(method, syntax) with
        {
            Kind = this,
        };

    public BoundQuery Bind(
        QueryMethod method,
        ContextSelection selection,
        ContextEntity entity,
        IReadOnlyList<Forwarder> forwarders
    ) => new(method, new ProbeQueryPlan(), []);

    public void Write(
        CodeWriter code,
        QueryMethod method,
        QueryPlan plan,
        BoundRepository repository,
        string name
    ) =>
        code.Line(
            $"{method.Modifiers} partial {method.Signature} => global::System.Threading.Tasks.ValueTask.FromResult(42L);"
        );
}
