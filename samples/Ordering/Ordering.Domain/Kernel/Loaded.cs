namespace Ordering.Domain.Kernel;

/// <summary>The state of a <see cref="Reference{T, TId}"/> that holds its target instance.</summary>
/// <typeparam name="T">The target entity.</typeparam>
/// <param name="Target">The target instance.</param>
public readonly record struct Loaded<T>(T Target)
    where T : class;
