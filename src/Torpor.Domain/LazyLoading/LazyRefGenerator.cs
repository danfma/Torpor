using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Torpor.Domain.LazyLoading;

/// <summary>
/// Generates <c>LazyRef&lt;T, TId&gt;</c> into the domain assembly (ADR-0008, Decision 2), into
/// <c>&lt;RootNamespace&gt;.LazyLoading</c>; the assembly name stands in when the root namespace is
/// not visible to the compiler.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class LazyRefGenerator : IIncrementalGenerator
{
    private const string RootNamespaceProperty = "build_property.RootNamespace";

    /// <inheritdoc/>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var rootNamespace = context
            .AnalyzerConfigOptionsProvider.Combine(context.CompilationProvider)
            .Select(static (input, _) => RootNamespaceOf(input.Left, input.Right));

        context.RegisterSourceOutput(rootNamespace, static (production, root) =>
            production.AddSource(
                LazyRefSource.HintName,
                SourceText.From(LazyRefSource.For(root), Encoding.UTF8)
            )
        );
    }

    private static string RootNamespaceOf(
        Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptionsProvider options,
        Compilation compilation
    ) =>
        options.GlobalOptions.TryGetValue(RootNamespaceProperty, out var root)
        && !string.IsNullOrWhiteSpace(root)
            ? root
            : compilation.AssemblyName ?? "Domain";
}
