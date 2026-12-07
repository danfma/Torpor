using System;

namespace Torpor.Sessions;

/// <summary>
/// A lazy reference points to a row that does not exist (ADR-0008, Decision 4): a dangling foreign
/// key, or a target that was deleted. Named as in NHibernate. It is not cached, so a later access asks again.
/// </summary>
public sealed class ObjectNotFoundException : InvalidOperationException
{
    /// <summary>Initializes the exception for a missing target.</summary>
    /// <param name="entityType">The type of the target entity.</param>
    /// <param name="identifier">The key that matched no row.</param>
    public ObjectNotFoundException(Type entityType, object identifier)
        : base(
            $"No '{entityType.FullName ?? entityType.Name}' with identifier '{identifier}' exists: the reference is dangling, or its target was deleted."
        )
    {
        EntityType = entityType;
        Identifier = identifier;
    }

    /// <summary>Gets the type of the target entity.</summary>
    public Type EntityType { get; }

    /// <summary>Gets the key that matched no row.</summary>
    public object Identifier { get; }
}
