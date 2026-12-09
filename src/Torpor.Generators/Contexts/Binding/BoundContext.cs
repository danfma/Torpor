using System.Collections.Generic;

namespace Torpor.Generators.Contexts.Binding;

/// <summary>A context that can be emitted: its declaration and the repositories it gets.</summary>
internal sealed record BoundContext(
    ContextDeclaration Declaration,
    IReadOnlyList<BoundRepository> Repositories,
    IReadOnlyList<RefusedRepository> RefusedRepositories
);
