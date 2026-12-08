using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Projections;

/// <summary>
/// One reference to <c>Transformers.AliasToBean&lt;T&gt;()</c> as the reader understood it: a call
/// to intercept with the type it projects, or the diagnostics that say why it stays as written.
/// A non-blocking diagnostic travels with a call that is still intercepted.
/// </summary>
/// <param name="Call">The call to intercept; null when a diagnostic blocks it.</param>
/// <param name="Diagnostics">What to report at the reference.</param>
internal sealed record AliasToBeanUse(
    InterceptedCall? Call,
    EquatableArray<PipelineDiagnostic> Diagnostics
);

/// <summary>A call the compiler lets an interceptor replace, and the type it projects.</summary>
/// <param name="Type">The projected type.</param>
/// <param name="Version">The version of the location encoding (<c>InterceptableLocation.Version</c>).</param>
/// <param name="Data">The opaque location (<c>InterceptableLocation.Data</c>).</param>
internal sealed record InterceptedCall(ProjectedType Type, int Version, string Data);

/// <summary>What one generated file holds: a projected type and every call site that projects it.</summary>
/// <param name="Type">The projected type.</param>
/// <param name="Locations">The call sites, ordered so the output does not depend on traversal order.</param>
internal sealed record Projection(ProjectedType Type, EquatableArray<CallLocation> Locations);

/// <summary>The arguments of one <c>[InterceptsLocation]</c>.</summary>
/// <param name="Version">The version of the location encoding.</param>
/// <param name="Data">The opaque location.</param>
internal sealed record CallLocation(int Version, string Data);
