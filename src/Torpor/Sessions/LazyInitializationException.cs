using System;

namespace Torpor.Sessions;

/// <summary>
/// A collection that was not initialized was read after its session was disposed (ADR-0009,
/// Decision 3). Named as in NHibernate. A many-to-one reference never throws it (ADR-0022): reading a
/// reference never touches the session.
/// </summary>
public sealed class LazyInitializationException : InvalidOperationException
{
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

    /// <summary>Gets the type of the members of the collection.</summary>
    public Type TargetType { get; }

    /// <summary>Gets the key of the owner of the collection.</summary>
    public object Identifier { get; }

    /// <summary>Gets the name of the collection field.</summary>
    public string Collection { get; }

    /// <summary>Gets the type of the entity that owns the collection.</summary>
    public Type OwnerType { get; }
}
