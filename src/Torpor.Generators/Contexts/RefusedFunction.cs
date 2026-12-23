using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts;

/// <summary>
/// A <c>[SqlFunction]</c> that cannot be used: the TORP0095 reported on it, and the name and the
/// number of arguments it meant to declare. A query that calls it says nothing more.
/// </summary>
internal sealed record RefusedFunction(string Name, int Arguments, PipelineDiagnostic Refusal);
