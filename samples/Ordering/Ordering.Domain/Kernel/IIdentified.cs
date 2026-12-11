namespace Ordering.Domain.Kernel;

/// <summary>
/// The identity of an entity, as the domain's own kernel states it. <see cref="Reference{T, TId}"/> reads
/// the key of a loaded target through it; Torpor never calls it (it reads the mapped identifier).
/// <c>Id</c> must be the identifier the entity's mapping declares.
/// </summary>
/// <typeparam name="TId">The identifier type.</typeparam>
public interface IIdentified<out TId>
{
    /// <summary>Gets the identifier.</summary>
    TId Id { get; }
}
