using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Mapping.Reading;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping;

/// <summary>
/// The instance fields that the mappings of one compilation read and write through generated
/// accessors, as definitions (ADR-0002, "Diagnostics on mapped fields"). Only a compilation that holds
/// both the domain source and its mappings has any: a field of another assembly is not in its source.
/// </summary>
internal static class MappedFields
{
    private const string ClassMappingMetadataName = "Torpor.Mapping.ClassMapping`1";

    /// <summary>
    /// Reads every mapping of <paramref name="compilation"/> the way the generator does, finding the
    /// candidates with the pipeline's own syntactic filter among the top-level classes of each tree,
    /// then resolves their references against each other as the pipeline does: a mapping that either
    /// step refuses generates nothing, so it uses no field.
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
        // A compilation that does not reference the mapping DSL has no mapping to look for.
        if (compilation.GetTypeByMetadataName(ClassMappingMetadataName) is null)
        {
            return ImmutableHashSet<IFieldSymbol>.Empty;
        }

        var reads = Read(compilation, modelOf, cancellation);

        if (reads.Count == 0)
        {
            return ImmutableHashSet<IFieldSymbol>.Empty;
        }

        // The same inputs as MappingPipeline.Register gives the hierarchy and reference resolution.
        var hierarchies = HierarchyResolver.ResolveAll([.. reads.Select(read => read.Result)]);

        var targets = hierarchies
            .Select(result =>
                result.Map is { } map ? map.AsTarget
                : result.Subclass is { } sub ? sub.AsTarget
                : null
            )
            .OfType<ReferenceTarget>();

        var entities = new MappedEntities(
            EquatableArray.From(targets),
            EquatableArray.From(
                hierarchies
                    .Where(result => result.Map is null && result.Subclass is null)
                    .Select(result => result.EntityIdentity)
            )
        );

        var referenceType = ReferenceTypes.Find(compilation) with
        {
            Problem = null,
            Declaration = null,
        };

        var fields = ImmutableHashSet.CreateBuilder<IFieldSymbol>(SymbolEqualityComparer.Default);

        for (var i = 0; i < reads.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();

            var resolved = ReferenceResolver.Resolve(hierarchies[i], entities, referenceType);

            if (resolved.Map is not null || resolved.Subclass is not null)
            {
                fields.UnionWith(reads[i].Fields);
            }
        }

        return fields.ToImmutable();
    }

    private static List<MappingFieldUse> Read(
        Compilation compilation,
        Func<SyntaxTree, SemanticModel> modelOf,
        CancellationToken cancellation
    )
    {
        var reads = new List<MappingFieldUse>();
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

                if (
                    MappingReader.ReadFieldUse(model, declaration, referenceType, cancellation) is
                    { } read
                )
                {
                    reads.Add(read);
                }
            }
        }

        return reads;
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
