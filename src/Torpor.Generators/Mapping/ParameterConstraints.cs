using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping;

/// <summary>The constraints of one type parameter of a reference type (ADR-0022, Decision 2), as strings.</summary>
/// <param name="Name">The type parameter's name.</param>
/// <param name="IsReferenceType">Whether it requires a reference type.</param>
/// <param name="IsValueType">Whether it requires a value type (<c>struct</c>).</param>
/// <param name="IsUnmanaged">Whether it requires an unmanaged type (<c>unmanaged</c>, which is more than <c>struct</c>).</param>
/// <param name="HasConstructor">Whether it requires a public parameterless constructor (<c>new()</c>).</param>
/// <param name="Types">The constraint types, spelled with <c>{0}</c> for the definition's target type parameter and <c>{1}</c> for its key.</param>
internal sealed record ParameterConstraints(
    string Name,
    bool IsReferenceType,
    bool IsValueType,
    bool IsUnmanaged,
    bool HasConstructor,
    EquatableArray<string> Types
);
