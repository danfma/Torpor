using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts;

/// <summary>A query accepted by its kind, or an attribute that leaves it to another generator.</summary>
internal sealed record QueryEligibility(IQueryKind? Kind, PipelineDiagnostic? SetAside);
