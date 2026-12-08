using System.Collections.Generic;
using Torpor.Generators.Contexts.Binding;
using Torpor.Generators.Contexts.Emission;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts;

/// <summary>
/// What one context produces: its file, when the class can be a context, and its diagnostics. The
/// two are registered as separate outputs.
/// </summary>
internal sealed record ContextOutput(
    string HintName,
    string? Source,
    EquatableArray<ContextDiagnostic> Diagnostics
)
{
    /// <summary>Binds a context to the entities selected for it and emits what the binding allows.</summary>
    public static ContextOutput Of(ContextSelection selection)
    {
        var diagnostics = new List<ContextDiagnostic>();
        var context = new ContextBinder(selection, diagnostics).Bind();

        return new ContextOutput(
            selection.Declaration.HintName,
            context is null ? null : ContextEmitter.Emit(context),
            EquatableArray.From(diagnostics)
        );
    }
}
