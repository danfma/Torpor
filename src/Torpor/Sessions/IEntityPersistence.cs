using System;
using System.Data.Common;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Loading;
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

    /// <summary>
    /// Gets the associations of the entity: the many-to-one edges the session ranks flushes by and
    /// sizes its loaders from (ADR-0008). <see cref="EntityAssociations.None"/> for an entity that
    /// references nothing.
    /// </summary>
    static abstract EntityAssociations Associations { get; }

    /// <summary>Reads the identifier of the current row from its key column, and nothing else.</summary>
    /// <typeparam name="TColumns">The column map; a struct, so the code is specialized per map.</typeparam>
    /// <param name="reader">The reader positioned on a row.</param>
    /// <param name="columns">Where each shape column is in the reader.</param>
    /// <returns>The identifier of the row.</returns>
    static abstract TId ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap;

    /// <summary>
    /// Creates an entity from the current row. The key column is neither read nor converted again:
    /// the entity takes <paramref name="id"/>, which <see cref="ReadId"/> read from the same row.
    /// </summary>
    /// <typeparam name="TColumns">The column map; a struct, so the code is specialized per map.</typeparam>
    /// <param name="reader">The reader positioned on a row.</param>
    /// <param name="columns">Where each shape column is in the reader.</param>
    /// <param name="id">The identifier of the row.</param>
    /// <returns>The hydrated entity.</returns>
    static abstract TEntity Hydrate<TColumns>(DbDataReader reader, TColumns columns, TId id)
        where TColumns : struct, IColumnMap;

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

    /// <summary>
    /// Wires the lazy associations of an entity to the session's loaders, as it is hydrated and as it
    /// is added (ADR-0008, Decision 3). Generated persistence always implements it, with an empty
    /// body for an entity without associations, which the JIT inlines away: an implementation cannot
    /// forget it, so no association is left unable to load without notice.
    /// </summary>
    /// <param name="entity">The entity.</param>
    /// <param name="loaders">The loaders of the session for this entity type.</param>
    static abstract void AttachLoaders(TEntity entity, AssociationLoaders loaders);

    /// <summary>Checks that the mapping agrees with the entity type; throws when it does not.</summary>
    static abstract void Verify();
}
