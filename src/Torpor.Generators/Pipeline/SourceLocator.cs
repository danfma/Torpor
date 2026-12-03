using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Pipeline;

/// <summary>
/// Turns a <see cref="SourceSpan"/> back into a location in the compilation's own syntax tree, so
/// <c>#pragma warning disable</c> and per-file severities apply to it (both are looked up through
/// the tree). One lookup by file path is built per reporting step.
/// </summary>
internal sealed class SourceLocator
{
    // A path shared by several trees maps to null: it does not identify one tree.
    private readonly Dictionary<string, SyntaxTree?> _trees = [];

    public SourceLocator(Compilation compilation)
    {
        foreach (var tree in compilation.SyntaxTrees)
        {
            if (tree.FilePath.Length == 0)
            {
                continue;
            }

            _trees[tree.FilePath] = _trees.ContainsKey(tree.FilePath) ? null : tree;
        }
    }

    /// <summary>
    /// A location in the tree with the span's path, when that path is unique and the span fits the
    /// tree; otherwise the external-file location, which pragmas cannot reach.
    /// </summary>
    public Location LocationOf(SourceSpan source) =>
        _trees.TryGetValue(source.FilePath, out var tree)
        && tree is not null
        && source.Span.End <= tree.Length
            ? Location.Create(tree, source.Span)
            : Location.Create(source.FilePath, source.Span, source.LineSpan);
}
