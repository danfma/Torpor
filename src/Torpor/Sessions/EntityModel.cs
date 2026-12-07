using System;
using Torpor.Sessions.Tracking;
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

    /// <summary>Creates the error for a caller that named another identifier type for this entity.</summary>
    /// <param name="requested">The identifier type the caller named.</param>
    /// <returns>The exception, naming both identifier types.</returns>
    public InvalidOperationException WrongIdentifier(Type requested) =>
        new(
            $"Entity '{EntityName}' is identified by '{IdName}', not '{requested.FullName ?? requested.Name}'."
        );

    /// <summary>Creates the per-session tracker of this entity, typed by the closed persistence.</summary>
    /// <param name="statements">The SQL the owning factory rendered for this entity.</param>
    /// <returns>A tracker that is an <see cref="EntityTracker{TEntity}"/> of the model's entity.</returns>
    public abstract EntityTracker CreateTracker(EntityStatements statements);
}

/// <summary>
/// What the session knows about an entity without naming its snapshot or persistence types. The
/// operations that need them (hydrate, capture, compare, bind) live on the tracker the model creates,
/// which is closed over both, so the session reaches them with one virtual call per operation.
/// </summary>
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

    /// <inheritdoc />
    public abstract override EntityTracker<TEntity, TId> CreateTracker(EntityStatements statements);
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

    /// <inheritdoc />
    public override EntityTracker<TEntity, TId> CreateTracker(EntityStatements statements) =>
        new EntityTracker<TEntity, TId, TSnapshot, TPersistence>(statements, flushRank: 0);
}
