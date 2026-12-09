using Microsoft.CodeAnalysis;
using Torpor.Generators.Contexts;
using Torpor.Generators.Contexts.Queries;
using Torpor.Generators.Mapping;

namespace Torpor.Generators.Tests.Contexts;

internal sealed class ProbeContextGenerator(QueryKinds kinds) : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var mappings = MappingPipeline.Register(context);

        ContextPipeline.Register(context, mappings, kinds);
    }
}
