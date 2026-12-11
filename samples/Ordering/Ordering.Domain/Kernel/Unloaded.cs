namespace Ordering.Domain.Kernel;

/// <summary>The state of a <see cref="Reference{T, TId}"/> that holds only the key of its target.</summary>
/// <typeparam name="TId">The identifier type of the target.</typeparam>
/// <param name="Key">The key the row points at.</param>
public readonly record struct Unloaded<TId>(TId Key)
    where TId : notnull;
