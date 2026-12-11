using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts;

/// <summary>
/// A partial method without a body, declared in a repository part. <see cref="Modifiers"/> are the
/// ones it declares, <c>partial</c> left out, and <see cref="Signature"/> is its return type, name
/// and parameters as the implementing declaration must repeat them. <see cref="Source"/> is what the
/// method's kind read of its own text.
/// </summary>
internal sealed record QueryMethod(
    string Name,
    string Modifiers,
    string Signature,
    bool IsGeneric,
    bool ReturnsByReference,
    QueryReturn Return,
    EquatableArray<QueryParameter> Parameters,
    SourceAnchor Identifier,
    string Kind,
    string Accessibility,
    QuerySource Source
);
