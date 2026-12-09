namespace Torpor.Generators.Contexts;

/// <summary>
/// A partial method of a repository part that would be a signature query but for an attribute
/// that hands it to another generator or a later slice: its name, the attribute as it is usually
/// written (<c>Description</c>) and where the attribute is.
/// </summary>
internal sealed record SetAsideMethod(string Name, string Attribute, SourceAnchor Anchor);
