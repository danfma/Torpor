using System;

namespace Torpor.Sessions;

/// <summary>
/// A reference points to a row that does not exist (ADR-0008, Decision 4; ADR-0022, Decision 4): a
/// dangling foreign key, or a target that was deleted. <c>Initialize</c> and a query's fetch throw it
/// and leave the reference as it was. Named as in NHibernate.
/// </summary>
public sealed class ObjectNotFoundException : InvalidOperationException
{
    /// <summary>Initializes the exception for a missing target.</summary>
    /// <param name="entityType">The type of the target entity.</param>
    /// <param name="identifier">The key that matched no row.</param>
    public ObjectNotFoundException(Type entityType, object identifier)
        : this(
            entityType,
            identifier,
            $"No '{entityType.FullName ?? entityType.Name}' with identifier '{identifier}' exists: the reference is dangling, or its target was deleted."
        ) { }

    /// <summary>Initializes the exception for a target no row of the session's tenant matches (ADR-0022, Decision 4).</summary>
    /// <param name="entityType">The type of the target entity.</param>
    /// <param name="identifier">The key that matched no row.</param>
    /// <param name="tenant">The tenant of the session, whose rows are the only ones it sees.</param>
    public ObjectNotFoundException(
        Type entityType,
        object identifier,
        MultiTenancy.TenantIdentifier tenant
    )
        : this(
            entityType,
            identifier,
            $"No '{entityType.FullName ?? entityType.Name}' with identifier '{identifier}' is visible to this session (tenant '{tenant.Value}'): the reference is dangling, or its target was deleted or belongs to another tenant."
        ) { }

    private ObjectNotFoundException(Type entityType, object identifier, string message)
        : base(message)
    {
        EntityType = entityType;
        Identifier = identifier;
    }

    /// <summary>Initializes the exception when a stateless <c>Refresh</c> matches no visible row (ADR-0033, Decision 9).</summary>
    internal static ObjectNotFoundException CannotRefresh(Type entityType, object identifier) =>
        new(
            entityType,
            identifier,
            $"No '{entityType.FullName ?? entityType.Name}' with identifier '{identifier}' exists, or it is not visible to this session: it cannot be refreshed."
        );

    /// <summary>Gets the type of the target entity.</summary>
    public Type EntityType { get; }

    /// <summary>Gets the key that matched no row.</summary>
    public object Identifier { get; }
}
