using Microsoft.CodeAnalysis;
using Torpor.Generators.Contexts;
using Torpor.Generators.Mapping;

namespace Torpor.Generators;

/// <summary>
/// The generator of a project that holds mappings. It composes two pipelines: the mappings', which
/// reads every <c>ClassMapping&lt;TEntity&gt;</c> and emits its persistence code and one registry
/// per assembly, and the session contexts', which builds on the mapped entities (ADR-0023). They
/// are one generator because a generator never sees another generator's output.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class MappingGenerator : IIncrementalGenerator
{
    /// <inheritdoc/>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var mappings = MappingPipeline.Register(context);

        ContextPipeline.Register(context, mappings);
    }
}
