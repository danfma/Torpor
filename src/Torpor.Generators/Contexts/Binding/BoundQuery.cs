namespace Torpor.Generators.Contexts.Binding;

/// <summary>
/// A query method and what it becomes; <see cref="Plan"/> is <see langword="null"/> for a method
/// in error, which is implemented with a body that throws.
/// </summary>
internal sealed record BoundQuery(QueryMethod Method, SignatureQuery? Plan);
