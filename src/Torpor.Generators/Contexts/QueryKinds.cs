using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Torpor.Generators.Contexts;

/// <summary>The registered languages, queried without a kind switch in the pipeline.</summary>
internal static class QueryKinds
{
    private static readonly IReadOnlyList<IQueryKind> Kinds = [new SignatureQueryKind()];

    public static QueryEligibility EligibilityOf(
        IMethodSymbol method,
        MethodDeclarationSyntax syntax,
        CancellationToken cancellation
    )
    {
        var choices = Kinds
            .Select(kind => kind.EligibilityOf(method, syntax, cancellation))
            .ToList();

        return choices.FirstOrDefault(choice => choice.Kind is not null)
            ?? choices.FirstOrDefault(choice => choice.SetAside is not null)
            ?? new QueryEligibility(null, null);
    }
}
