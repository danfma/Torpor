using System.Linq;
using Torpor.Generators.Contexts.Binding;
using Torpor.Generators.Contexts.Emission;
using Torpor.Generators.Contexts.Queries;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts;

/// <summary>
/// What one context produces: its file, when the class can be a context, and its diagnostics. The
/// two are registered as separate outputs.
/// </summary>
internal sealed record ContextOutput(
    string HintName,
    string? Source,
    EquatableArray<PipelineDiagnostic> Diagnostics
)
{
    /// <summary>Binds a context to the entities selected for it and emits what the binding allows.</summary>
    public static ContextOutput Of(ContextSelection selection, QueryKinds kinds)
    {
        var binding = ContextBinder.Bind(selection, kinds);

        return new ContextOutput(
            selection.Declaration.HintName,
            binding.Context is null ? null : ContextEmitter.Emit(binding.Context),
            EquatableArray.From(
                selection
                    .Declaration.RefusedFunctions.Select(function => function.Refusal)
                    .Concat(binding.Diagnostics)
            )
        );
    }
}
