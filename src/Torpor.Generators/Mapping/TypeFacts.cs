using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping;

/// <summary>
/// What the reader records of the target or the key of a reference so a constraint of the reference
/// type is decided on strings, away from symbols (ADR-0022, Decision 2): the type as the constraints
/// spell it, whether it is a value type, and every interface and base type it has.
/// </summary>
/// <param name="Text">The type, spelled as a constraint type is.</param>
/// <param name="IsValueType">Whether the type is a value type.</param>
/// <param name="IsUnmanaged">Whether the type is an unmanaged type.</param>
/// <param name="HasConstructor">Whether the type has a public parameterless constructor, as a value type always does.</param>
/// <param name="Implements">Every interface and base type of the type, spelled as <paramref name="Text"/> is.</param>
internal sealed record TypeFacts(
    string Text,
    bool IsValueType,
    bool IsUnmanaged,
    bool HasConstructor,
    EquatableArray<string> Implements
);
