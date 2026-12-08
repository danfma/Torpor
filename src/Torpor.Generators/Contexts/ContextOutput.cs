using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts;

/// <summary>The generated source of one context and the diagnostics its queries raised.</summary>
internal sealed record ContextOutput(
    string HintName,
    string Source,
    EquatableArray<PipelineDiagnostic> Diagnostics
);
