using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace Torpor.Sessions.Associations;

/// <summary>
/// Reads the collection field of an entity, so a batch load finds the other uninitialized
/// collections of an edge without reflection (ADR-0017, Decision 6). Generated code creates one per
/// collection edge from a static lambda over its existing accessor.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class CollectionFieldReader
{
    private protected CollectionFieldReader() { }

    /// <summary>Gets the entity type whose field this reads.</summary>
    internal abstract Type EntityType { get; }

    /// <summary>Gets the member type of the collection.</summary>
    internal abstract Type ChildType { get; }

    /// <summary>Creates the reader of one collection field.</summary>
    /// <typeparam name="TEntity">The entity that owns the field.</typeparam>
    /// <typeparam name="TChild">The member entity.</typeparam>
    /// <param name="read">Reads the field of an entity.</param>
    /// <returns>The reader.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static CollectionFieldReader For<TEntity, TChild>(Func<TEntity, IList<TChild>> read)
        where TEntity : class
        where TChild : class
    {
        ArgumentNullException.ThrowIfNull(read);

        return new Typed<TEntity, TChild>(read);
    }

    /// <summary>Reads the field of an entity of <see cref="EntityType"/>.</summary>
    internal abstract object? Read(object entity);

    private sealed class Typed<TEntity, TChild>(Func<TEntity, IList<TChild>> read)
        : CollectionFieldReader
        where TEntity : class
        where TChild : class
    {
        internal override Type EntityType => typeof(TEntity);

        internal override Type ChildType => typeof(TChild);

        // A sibling of the declaring type in a table-per-hierarchy has no such field (ADR-0034).
        internal override object? Read(object entity) =>
            entity is TEntity declaring ? read(declaring) : null;
    }
}
