namespace Torpor.Generators.Contexts;

/// <summary>
/// The element of a parameter that is an array or a collection, as generated code names it, and
/// whether that collection is of a reference type, which may be null.
/// </summary>
internal sealed record QueryElement(
    string Type,
    bool IsNullable,
    bool IsOfArray,
    bool IsOfReference
);
