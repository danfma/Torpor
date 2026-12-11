namespace Torpor.Generators.Contexts.Queries;

/// <summary>
/// What a query plan needs of the repository it is written in: the entity the repository is of
/// and the private field that holds its session, which every generated body goes through. A
/// plan knows nothing else of the repository, so the kinds do not depend on the binding.
/// </summary>
internal sealed record QueryTarget(ContextEntity Entity, string SessionField);
