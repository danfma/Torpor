using System.Collections.Generic;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Contexts;
using Torpor.Generators.Contexts.Binding;
using Torpor.Generators.Contexts.Queries;
using Torpor.Generators.Contexts.Queries.Signatures;

namespace Torpor.Generators.Tests.Contexts;

internal sealed record ProbeQueryKind(
    bool IsAccepted = true,
    string? RecognisedAttribute = null,
    bool FailOnEligibility = false
) : IQueryKind
{
    public string Key => "probe";

    public bool Recognises(AttributeData attribute) =>
        attribute.AttributeClass?.Name == RecognisedAttribute;

    public bool Accepts(
        IMethodSymbol method,
        MethodDeclarationSyntax syntax,
        CancellationToken cancellation
    ) =>
        FailOnEligibility
            ? throw new System.InvalidOperationException(
                "The registry evaluated a kind after acceptance."
            )
            : IsAccepted;

    public QueryMethod Read(IMethodSymbol method, MethodDeclarationSyntax syntax) =>
        new SignatureQueryKind().Read(method, syntax) with
        {
            Kind = Key,
        };

    public BoundQuery Bind(
        QueryMethod method,
        ContextSelection selection,
        ContextEntity entity,
        IReadOnlyList<Forwarder> forwarders
    ) => BoundQuery.Planned(method, new ProbeQueryPlan());
}
