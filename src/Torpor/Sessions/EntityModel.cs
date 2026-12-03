using System;
using Torpor.Sql;

namespace Torpor.Sessions;

/// <summary>The non-generic root, so a catalog can hold models of different entities in one array.</summary>
internal abstract class EntityModel
{
    protected EntityModel(
        string entityName,
        string idName,
        string persistenceName,
        EntityShape shape
    )
    {
        ArgumentNullException.ThrowIfNull(shape);

        EntityName = entityName;
        IdName = idName;
        PersistenceName = persistenceName;
        Shape = shape;
    }

    public string EntityName { get; }

    public string IdName { get; }

    /// <summary>The generated persistence type the model closes over, for diagnostics.</summary>
    public string PersistenceName { get; }

    public EntityShape Shape { get; }

    public abstract void Verify();
}

/// <summary>What the session knows about an entity without naming its snapshot or persistence types.</summary>
internal abstract class EntityModel<TEntity, TId> : EntityModel
    where TEntity : class
    where TId : notnull, IEquatable<TId>
{
    protected EntityModel(string persistenceName, EntityShape shape)
        : base(
            typeof(TEntity).FullName ?? typeof(TEntity).Name,
            typeof(TId).FullName ?? typeof(TId).Name,
            persistenceName,
            shape
        ) { }
}

/// <summary>
/// Closes the generated persistence, so calls through <typeparamref name="TPersistence"/> are
/// resolved statically and the inner loops stay monomorphic.
/// </summary>
internal sealed class EntityModel<TEntity, TId, TSnapshot, TPersistence> : EntityModel<TEntity, TId>
    where TEntity : class
    where TId : notnull, IEquatable<TId>
    where TSnapshot : struct
    where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
{
    public EntityModel()
        : base(typeof(TPersistence).FullName ?? typeof(TPersistence).Name, TPersistence.Shape) { }

    public override void Verify() => TPersistence.Verify();
}
