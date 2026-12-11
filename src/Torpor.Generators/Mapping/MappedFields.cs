using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Mapping.Reading;

namespace Torpor.Generators.Mapping;

/// <summary>
/// The instance fields that the mappings of one compilation read and write through generated
/// accessors, as definitions (ADR-0002, "Diagnostics on mapped fields"). Only a compilation that holds
/// both the domain source and its mappings has any: a field of another assembly is not in its source.
/// </summary>
internal static class MappedFields
{
    /// <summary>
    /// Reads every mapping of <paramref name="compilation"/> the way the generator does, finding the
    /// candidates with the pipeline's own syntactic filter among the top-level classes of each tree.
    /// </summary>
    /// <param name="compilation">The compilation, generated trees included.</param>
    /// <param name="modelOf">The semantic model of a tree, from the host's cache.</param>
    /// <param name="cancellation">Cancels the read.</param>
    public static ImmutableHashSet<IFieldSymbol> Of(
        Compilation compilation,
        Func<SyntaxTree, SemanticModel> modelOf,
        CancellationToken cancellation
    )
    {
        var fields = ImmutableHashSet.CreateBuilder<IFieldSymbol>(SymbolEqualityComparer.Default);
        var referenceType = default(INamedTypeSymbol);
        var referenceTypeRead = false;

        foreach (var tree in compilation.SyntaxTrees)
        {
            var model = default(SemanticModel);

            foreach (var declaration in Candidates(tree.GetRoot(cancellation)))
            {
                cancellation.ThrowIfCancellationRequested();

                if (!referenceTypeRead)
                {
                    referenceType = ReferenceTypes.AcceptedDefinition(compilation);
                    referenceTypeRead = true;
                }

                model ??= modelOf(tree);

                fields.UnionWith(
                    MappingReader.ReadFieldUse(model, declaration, referenceType, cancellation)
                );
            }
        }

        return fields.ToImmutable();
    }

    /// <summary>
    /// The classes the mapping pipeline would read, among those declared at the top level of a file
    /// or a namespace: a nested mapping is refused (TORP0010), and no member body is entered.
    /// </summary>
    private static IEnumerable<ClassDeclarationSyntax> Candidates(SyntaxNode root) =>
        root.DescendantNodes(static node =>
                node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax
            )
            .Where(MappingPipeline.IsMappingCandidate)
            .Cast<ClassDeclarationSyntax>();
}
