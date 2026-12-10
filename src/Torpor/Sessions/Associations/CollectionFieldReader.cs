using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace Torpor.Sessions.Associations;

/// <summary>
/// Reads the collection field of an entity, so a batch load finds the other uninitialized
/// collections of an edge without reflection (ADR-0017, Decision 6), and, for an edge whose child
/// holds a full reference to the owner, hands the owner to a child the collection loaded
/// (ADR-0022, Decision 4). Generated code creates one per collection edge from static lambdas over
/// its existing accessors.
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
    /// <param name="adopt">
    /// Gives a child the collection loaded its owner as the loaded target of its reference, when that
    /// reference holds only the owner's key; <see langword="null"/> when the child's reference is a key-only member.
    /// </param>
    /// <returns>The reader.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static CollectionFieldReader For<TEntity, TChild>(
        Func<TEntity, IList<TChild>> read,
        Action<TChild, TEntity>? adopt = null
    )
        where TEntity : class
        where TChild : class
    {
        ArgumentNullException.ThrowIfNull(read);

        return new Typed<TEntity, TChild>(read, adopt);
    }

    /// <summary>Gets whether a child the collection loaded is given its owner.</summary>
    internal abstract bool AdoptsOwner { get; }

    /// <summary>Gives a child its owner, when the child's reference holds only the owner's key.</summary>
    internal abstract void Adopt(object child, object owner);

    /// <summary>Reads the field of an entity of <see cref="EntityType"/>.</summary>
    internal abstract object? Read(object entity);

    private sealed class Typed<TEntity, TChild>(
        Func<TEntity, IList<TChild>> read,
        Action<TChild, TEntity>? adopt
    ) : CollectionFieldReader
        where TEntity : class
        where TChild : class
    {
        internal override Type EntityType => typeof(TEntity);

        internal override Type ChildType => typeof(TChild);

        internal override bool AdoptsOwner => adopt is not null;

        internal override object? Read(object entity) => read((TEntity)entity);

        internal override void Adopt(object child, object owner) =>
            adopt?.Invoke((TChild)child, (TEntity)owner);
    }
}
