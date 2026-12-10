namespace Torpor.Generators.Contexts;

/// <summary>
/// The rule a class breaks, as a fact the reader found; <see cref="BaseClass"/> names the base
/// class when that is the rule. The binder writes the sentence.
/// </summary>
internal sealed record ContextClassProblem(ContextClassProblemKind Kind, string? BaseClass = null);
