using System;
using System.Data.Common;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Sessions;

/// <summary>
/// The runtime contract of generated persistence for one entity. Every member is CPU-only: nothing
/// here performs or assumes I/O, so the session can use it from both its sync and async paths.
/// </summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
/// <typeparam name="TId">The identifier type.</typeparam>
/// <typeparam name="TSnapshot">The per-entity snapshot compared at flush.</typeparam>
public interface IEntityPersistence<TEntity, TId, TSnapshot>
    where TEntity : class
    where TId : notnull, IEquatable<TId>
    where TSnapshot : struct
{
    /// <summary>Gets the table, columns and key of the entity.</summary>
    static abstract EntityShape Shape { get; }

    /// <summary>Creates an entity from the current row, reading columns in shape order.</summary>
    /// <param name="reader">The reader positioned on a row.</param>
    /// <returns>The hydrated entity.</returns>
    static abstract TEntity Hydrate(DbDataReader reader);

    /// <summary>Captures the persisted state of an entity.</summary>
    /// <param name="entity">The entity.</param>
    /// <returns>The snapshot.</returns>
    static abstract TSnapshot Capture(TEntity entity);

    /// <summary>Gets the identifier of an entity.</summary>
    /// <param name="entity">The entity.</param>
    /// <returns>The identifier.</returns>
    static abstract TId IdOf(TEntity entity);

    /// <summary>Compares an entity with its snapshot.</summary>
    /// <param name="entity">The entity.</param>
    /// <param name="snapshot">The snapshot captured when it was loaded.</param>
    /// <returns>The ordinals of the columns whose member changed.</returns>
    static abstract ColumnSet Changes(TEntity entity, in TSnapshot snapshot);

    /// <summary>Binds the key parameters, in key order.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="sink">Where to add the parameters.</param>
    static abstract void BindId(TId id, ParameterSink sink);

    /// <summary>Binds every column, in shape order.</summary>
    /// <param name="entity">The entity.</param>
    /// <param name="sink">Where to add the parameters.</param>
    static abstract void BindInsert(TEntity entity, ParameterSink sink);

    /// <summary>Binds the changed columns in ascending ordinal order, then the key.</summary>
    /// <param name="entity">The entity.</param>
    /// <param name="changes">The columns to bind; must not be empty and never holds a key column.</param>
    /// <param name="sink">Where to add the parameters.</param>
    /// <exception cref="System.ArgumentException"><paramref name="changes"/> is empty.</exception>
    /// <exception cref="System.ArgumentOutOfRangeException"><paramref name="changes"/> holds a key ordinal or one outside the shape.</exception>
    static abstract void BindUpdate(TEntity entity, ColumnSet changes, ParameterSink sink);

    /// <summary>Checks that the mapping agrees with the entity type; throws when it does not.</summary>
    static abstract void Verify();
}
