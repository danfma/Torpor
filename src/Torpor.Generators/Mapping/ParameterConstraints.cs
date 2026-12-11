using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping;

/// <summary>The constraints of one type parameter of a reference type (ADR-0022, Decision 2), as strings.</summary>
/// <param name="Name">The type parameter's name.</param>
/// <param name="IsReferenceType">Whether it requires a reference type.</param>
/// <param name="IsValueType">Whether it requires a value type.</param>
/// <param name="Types">The constraint types, spelled with the definition's type parameter names.</param>
internal sealed record ParameterConstraints(
    string Name,
    bool IsReferenceType,
    bool IsValueType,
    EquatableArray<string> Types
);
