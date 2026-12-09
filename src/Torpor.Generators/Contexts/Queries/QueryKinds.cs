using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Contexts.Binding;
using Torpor.Generators.Contexts.Queries.Signatures;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Queries;

/// <summary>The registered languages, queried without a kind switch in the pipeline.</summary>
internal sealed class QueryKinds
{
    private readonly IReadOnlyList<IQueryKind> _kinds;

    public QueryKinds(IReadOnlyList<IQueryKind> kinds) => _kinds = kinds;

    public static QueryKinds Default { get; } = new([new SignatureQueryKind()]);

    public IQueryKind Of(string key) => _kinds.First(kind => kind.Key == key);

    public QueryEligibility EligibilityOf(
        IMethodSymbol method,
        MethodDeclarationSyntax syntax,
        CancellationToken cancellation
    )
    {
        foreach (var kind in _kinds)
        {
            if (kind.Accepts(method, syntax, cancellation))
            {
                return QueryEligibility.Accepted(kind.Key);
            }
        }

        var known = method
            .GetAttributes()
            .FirstOrDefault(attribute =>
                attribute.AttributeClass is { TypeKind: not TypeKind.Error }
                && attribute.ApplicationSyntaxReference is not null
                && !_kinds.Any(kind => kind.Recognises(attribute))
            );

        return known is null
            ? QueryEligibility.Ignored
            : QueryEligibility.SetAside(
                PipelineDiagnostic.Of(
                    ContextDiagnostics.MethodSetAside,
                    SourceAnchor.Of(known.ApplicationSyntaxReference!.GetSyntax(cancellation)),
                    method.Name,
                    NameOf(known.AttributeClass!)
                )
            );
    }

    private static string NameOf(INamedTypeSymbol attribute) =>
        attribute.Name.EndsWith("Attribute", StringComparison.Ordinal)
        && attribute.Name.Length > "Attribute".Length
            ? attribute.Name.Substring(0, attribute.Name.Length - "Attribute".Length)
            : attribute.Name;
}
