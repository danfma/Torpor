using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>
/// One run of the generator: what it produced, the compilation with its files, and the
/// diagnostics the driver itself hands to the build, after its own filtering.
/// </summary>
internal sealed record ContextRun(
    GeneratorDriverRunResult Run,
    Compilation Output,
    ImmutableArray<Diagnostic> Delivered
)
{
    /// <summary>The run and its compilation, for the tests that need nothing else.</summary>
    public void Deconstruct(out GeneratorDriverRunResult run, out Compilation output)
    {
        run = Run;
        output = Output;
    }
}
