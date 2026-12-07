using System;

namespace Torpor.Sessions;

/// <summary>
/// An unloaded lazy reference was read after its session was disposed (ADR-0008, Decision 4).
/// Named as in NHibernate. A reference that was loaded keeps working. A collection read before it was
/// initialized, after its session was disposed, throws it too (ADR-0009, Decision 3).
/// </summary>
public sealed class LazyInitializationException : InvalidOperationException
{
    /// <summary>Initializes the exception for a reference that cannot load.</summary>
    /// <param name="targetType">The type of the target entity.</param>
    /// <param name="identifier">The key of the target.</param>
    /// <param name="ownerType">The type of the entity that holds the reference.</param>
    public LazyInitializationException(Type targetType, object identifier, Type ownerType)
        : base(
            $"Could not load {targetType.Name} '{identifier}' for {ownerType.Name}: the session that read it is disposed. Load references before disposing the session."
        )
    {
        TargetType = targetType;
        Identifier = identifier;
        OwnerType = ownerType;
    }

    /// <summary>Initializes the exception for a collection that cannot load.</summary>
    /// <param name="childType">The type of the members of the collection.</param>
    /// <param name="collection">The name of the collection field.</param>
    /// <param name="ownerIdentifier">The key of the entity that owns the collection.</param>
    /// <param name="ownerType">The type of the entity that owns the collection.</param>
    public LazyInitializationException(
        Type childType,
        string collection,
        object ownerIdentifier,
        Type ownerType
    )
        : base(
            $"Could not load the {childType.Name} collection '{collection}' of {ownerType.Name} '{ownerIdentifier}': the session that read it is disposed. Initialize collections before disposing the session."
        )
    {
        TargetType = childType;
        Identifier = ownerIdentifier;
        OwnerType = ownerType;
        Collection = collection;
    }

    /// <summary>Gets the type of the target entity, or of the members of the collection.</summary>
    public Type TargetType { get; }

    /// <summary>Gets the key of the target, or of the owner of the collection.</summary>
    public object Identifier { get; }

    /// <summary>Gets the name of the collection field; <see langword="null"/> for a reference.</summary>
    public string? Collection { get; }

    /// <summary>Gets the type of the entity that holds the reference.</summary>
    public Type OwnerType { get; }
}
