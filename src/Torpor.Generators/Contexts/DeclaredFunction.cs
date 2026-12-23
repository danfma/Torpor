using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts;

/// <summary>A function a <c>[SqlFunction]</c> of the context declares, with types as generated code names them.</summary>
internal sealed record DeclaredFunction(
    string Name,
    string Result,
    EquatableArray<string> Arguments
)
{
    /// <summary>The schema of <c>schema.identifier</c>, or <see langword="null"/>.</summary>
    public string? Schema => Name.IndexOf('.') is var dot and > 0 ? Name.Substring(0, dot) : null;
}
