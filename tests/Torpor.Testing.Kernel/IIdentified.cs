namespace Torpor.Testing.Kernel;

/// <summary>
/// The identity of an entity, as the fixtures' own kernel states it (ADR-0022, Decision 1, option K2):
/// <see cref="Reference{T, TId}"/> reads the key of a loaded target through it. Torpor never calls it.
/// </summary>
/// <typeparam name="TId">The identifier type.</typeparam>
public interface IIdentified<out TId>
{
    /// <summary>Gets the identifier.</summary>
    TId Id { get; }
}
