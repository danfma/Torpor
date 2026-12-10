using System;

namespace Torpor.Sessions.Associations;

/// <summary>
/// A many-to-one association of an entity (ADR-0008, ADR-0022): the entity its reference points to.
/// The session ranks entity types by these edges, so a parent is written before the children that
/// reference it. A full reference carries the field that loads its target; a key-only member has none
/// and cannot be initialized or fetched. Created only through <see cref="Reference"/> and
/// <see cref="KeyOnly"/>, so a generator that forgot the field of a full reference cannot produce a
/// silently key-only edge.
/// </summary>
public readonly record struct ManyToOneEdge
{
    private ManyToOneEdge(Type target, string column, ReferenceField? field)
    {
        Target = target;
        Column = column;
        Field = field;
    }

    /// <summary>Gets the CLR type of the target entity.</summary>
    public Type Target { get; }

    /// <summary>Gets the entity's column that holds the target's key, which a collection of the target loads by.</summary>
    public string Column { get; }

    /// <summary>Gets whether the member holds only the key: it ranks the flush but cannot be loaded.</summary>
    public bool IsKeyOnly => Field is null;

    internal ReferenceField? Field { get; }

    /// <summary>Creates the edge of a full reference.</summary>
    /// <param name="target">The CLR type of the target entity.</param>
    /// <param name="column">The entity's column that holds the target's key.</param>
    /// <param name="field">The field that reads the key of a key-only reference and writes a loaded target.</param>
    /// <returns>The edge.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="target"/> or <paramref name="field"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="column"/> is empty.</exception>
    public static ManyToOneEdge Reference(Type target, string column, ReferenceField field)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(column);
        ArgumentNullException.ThrowIfNull(field);

        return new ManyToOneEdge(target, column, field);
    }

    /// <summary>Creates the edge of a member that holds only the key.</summary>
    /// <param name="target">The CLR type of the target entity.</param>
    /// <param name="column">The entity's column that holds the target's key.</param>
    /// <returns>The edge.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="target"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="column"/> is empty.</exception>
    public static ManyToOneEdge KeyOnly(Type target, string column)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(column);

        return new ManyToOneEdge(target, column, null);
    }
}
