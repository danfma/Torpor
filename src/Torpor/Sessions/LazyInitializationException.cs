using System;

namespace Torpor.Sessions;

/// <summary>
/// An unloaded lazy reference was read after its session was disposed (ADR-0008, Decision 4).
/// Named as in NHibernate. A reference that was loaded keeps working.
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

    /// <summary>Gets the type of the target entity.</summary>
    public Type TargetType { get; }

    /// <summary>Gets the key of the target.</summary>
    public object Identifier { get; }

    /// <summary>Gets the type of the entity that holds the reference.</summary>
    public Type OwnerType { get; }
}
