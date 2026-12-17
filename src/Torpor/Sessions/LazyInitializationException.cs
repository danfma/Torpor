using System;

namespace Torpor.Sessions;

/// <summary>
/// A collection that was not initialized was read after its session was disposed (ADR-0009,
/// Decision 3), or after its owner was evicted or its session cleared (ADR-0031). Named as in NHibernate. A many-to-one reference never throws it (ADR-0022): reading a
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
        : this(
            childType,
            collection,
            ownerIdentifier,
            ownerType,
            "the session that read it is disposed. Initialize collections before disposing the session."
        ) { }

    /// <summary>Initializes the exception for a collection whose owner the session evicted or cleared (ADR-0031).</summary>
    internal static LazyInitializationException Evicted(
        Type childType,
        string collection,
        object ownerIdentifier,
        Type ownerType
    ) =>
        new(
            childType,
            collection,
            ownerIdentifier,
            ownerType,
            "its owner was evicted from the session that read it, or that session was cleared. Initialize collections before evicting their owner."
        );

    /// <summary>Initializes the exception for an unfetched collection on an entity read by a stateless session (ADR-0033, Decision 5).</summary>
    internal static LazyInitializationException Stateless(
        Type childType,
        string collection,
        object ownerIdentifier,
        Type ownerType
    ) =>
        new(
            childType,
            collection,
            ownerIdentifier,
            ownerType,
            "it was read by a stateless session, which never loads collections lazily. Fetch the collection in the query or read the children with a query of their own."
        );

    private LazyInitializationException(
        Type childType,
        string collection,
        object ownerIdentifier,
        Type ownerType,
        string reason
    )
        : base(
            $"Could not load the {childType.Name} collection '{collection}' of {ownerType.Name} '{ownerIdentifier}': {reason}"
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
