using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Contexts.Binding;
using Torpor.Generators.Contexts.Emission;
using Torpor.Generators.Contexts.Reading;
using Torpor.Generators.Emission;
using Torpor.Generators.Mapping.Reading;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts;

/// <summary>The attribute-free, equality-by-parameter-name query language.</summary>
internal sealed record SignatureQueryKind : IQueryKind
{
    private static readonly IReadOnlyCollection<string> InertNamespaces =
    [
        "System.Diagnostics",
        "JetBrains.Annotations",
    ];

    private static readonly IReadOnlyCollection<string> InertAttributes =
    [
        "System.ObsoleteAttribute",
        "System.ComponentModel.EditorBrowsableAttribute",
        "System.Runtime.CompilerServices.MethodImplAttribute",
    ];

    public QueryEligibility EligibilityOf(
        IMethodSymbol method,
        MethodDeclarationSyntax syntax,
        CancellationToken cancellation
    )
    {
        var other = method.GetAttributes().Where(attribute => !IsInert(attribute)).ToList();

        if (other.Count == 0)
        {
            return new(this, null);
        }

        var known = other.FirstOrDefault(attribute =>
            attribute.AttributeClass is { TypeKind: not TypeKind.Error }
            && attribute.ApplicationSyntaxReference is not null
        );

        return new(
            null,
            known is null
                ? null
                : PipelineDiagnostic.Of(
                    ContextDiagnostics.MethodSetAside,
                    SourceAnchor.Of(known.ApplicationSyntaxReference!.GetSyntax(cancellation)),
                    method.Name,
                    NameOf(known.AttributeClass!)
                )
        );
    }

    public QueryMethod Read(IMethodSymbol method, MethodDeclarationSyntax syntax) =>
        QueryMethodReader.Read(method, syntax, this);

    public BoundQuery Bind(
        QueryMethod method,
        ContextSelection selection,
        ContextEntity entity,
        IReadOnlyList<Forwarder> forwarders
    ) => new SignatureQueryBinder(selection, entity, forwarders).Bind(method);

    public void Write(
        CodeWriter code,
        QueryMethod method,
        QueryPlan plan,
        BoundRepository repository,
        string name
    ) => SignatureQueryEmitter.Write(code, method, (SignatureQuery)plan, repository, name);

    private static string NameOf(INamedTypeSymbol attribute) =>
        attribute.Name.EndsWith("Attribute", StringComparison.Ordinal)
        && attribute.Name.Length > "Attribute".Length
            ? attribute.Name.Substring(0, attribute.Name.Length - "Attribute".Length)
            : attribute.Name;

    private static bool IsInert(AttributeData attribute)
    {
        if (attribute.AttributeClass is not { TypeKind: not TypeKind.Error } type)
        {
            return false;
        }

        var declaredIn = type.ContainingNamespace.ToDisplayString();

        return InertAttributes.Contains(ClrIdentity.MetadataNameOf(type))
            || InertNamespaces.Any(inert =>
                declaredIn == inert || declaredIn.StartsWith(inert + ".", StringComparison.Ordinal)
            );
    }
}
