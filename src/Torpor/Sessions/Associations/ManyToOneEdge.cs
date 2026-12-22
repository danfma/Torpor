using System;
using Torpor.Sql;

namespace Torpor.Sessions.Associations;

/// <summary>
/// A many-to-one association of an entity (ADR-0008, ADR-0022): the entity its reference points to.
/// The session ranks entity types by these edges, so a parent is written before the children that
/// reference it. A full reference carries the field that loads its target; a key-only member has none
/// and cannot be initialized or fetched. Created only through
/// <see cref="Reference(Type, KeyColumns, ReferenceField)"/> and <see cref="KeyOnly(Type, KeyColumns)"/>
/// (or their one-column and declaring-type forms), so a generator that forgot the field of a full reference cannot
/// produce a silently key-only edge. The columns are the target key's, in its leaf order (ADR-0026).
/// </summary>
public readonly record struct ManyToOneEdge
{
    private readonly Type? _keyOnlyDeclaringType;

    private ManyToOneEdge(
        Type target,
        KeyColumns columns,
        ReferenceField? field,
        Type? keyOnlyDeclaringType = null
    )
    {
        Target = target;
        Columns = columns;
        Field = field;
        _keyOnlyDeclaringType = keyOnlyDeclaringType;
    }

    /// <summary>Gets the CLR type of the target entity.</summary>
    public Type Target { get; }

    /// <summary>
    /// Gets the entity's columns that hold the target's key, in the key's leaf order (ADR-0026); one
    /// for an ordinary key. A collection of the target loads by them.
    /// </summary>
    public KeyColumns Columns { get; }

    /// <summary>Gets whether the member holds only the key: it ranks the flush but cannot be loaded.</summary>
    public bool IsKeyOnly => Field is null;

    internal ReferenceField? Field { get; }

    /// <summary>
    /// The type that declares the member, which in a table-per-hierarchy may be a subtype of the
    /// entity (ADR-0034, §4.2); <see langword="null"/> for a key-only member every row of the entity has.
    /// </summary>
    internal Type? DeclaringType => Field?.EntityType ?? _keyOnlyDeclaringType;

    /// <summary>Creates the edge of a full reference whose key is one column.</summary>
    /// <param name="target">The CLR type of the target entity.</param>
    /// <param name="column">The entity's column that holds the target's key.</param>
    /// <param name="field">The field that reads the key of a key-only reference and writes a loaded target.</param>
    /// <returns>The edge.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="target"/> or <paramref name="field"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="column"/> is empty.</exception>
    public static ManyToOneEdge Reference(Type target, string column, ReferenceField field)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(column);

        return Reference(target, KeyColumns.Of(column), field);
    }

    /// <summary>Creates the edge of a full reference.</summary>
    /// <param name="target">The CLR type of the target entity.</param>
    /// <param name="columns">The entity's columns that hold the target's key, in the key's leaf order.</param>
    /// <param name="field">The field that reads the key of a key-only reference and writes a loaded target.</param>
    /// <returns>The edge.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="target"/>, <paramref name="columns"/> or <paramref name="field"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">A column is empty.</exception>
    public static ManyToOneEdge Reference(Type target, KeyColumns columns, ReferenceField field)
    {
        ArgumentNullException.ThrowIfNull(target);
        RequireComplete(columns);
        ArgumentNullException.ThrowIfNull(field);

        return new ManyToOneEdge(target, columns, field);
    }

    /// <summary>Creates the edge of a member that holds only a key of one column.</summary>
    /// <param name="target">The CLR type of the target entity.</param>
    /// <param name="column">The entity's column that holds the target's key.</param>
    /// <returns>The edge.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="target"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="column"/> is empty.</exception>
    public static ManyToOneEdge KeyOnly(Type target, string column)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(column);

        return KeyOnly(target, KeyColumns.Of(column));
    }

    /// <summary>Creates the edge of a member that holds only the key.</summary>
    /// <param name="target">The CLR type of the target entity.</param>
    /// <param name="columns">The entity's columns that hold the target's key, in the key's leaf order.</param>
    /// <returns>The edge.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="target"/> or <paramref name="columns"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">A column is empty.</exception>
    public static ManyToOneEdge KeyOnly(Type target, KeyColumns columns)
    {
        ArgumentNullException.ThrowIfNull(target);
        RequireComplete(columns);

        return new ManyToOneEdge(target, columns, null);
    }

    /// <summary>
    /// Creates the edge of a member of one column that holds only the key and that a subtype of a
    /// table-per-hierarchy entity declares (ADR-0034, §4.2).
    /// </summary>
    /// <param name="target">The CLR type of the target entity.</param>
    /// <param name="column">The entity's column that holds the target's key.</param>
    /// <param name="declaringType">The type that declares the member: the only rows that write the column.</param>
    /// <returns>The edge.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="target"/> or <paramref name="declaringType"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="column"/> is empty.</exception>
    public static ManyToOneEdge KeyOnly(Type target, string column, Type declaringType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(column);

        return KeyOnly(target, KeyColumns.Of(column), declaringType);
    }

    /// <summary>
    /// Creates the edge of a member that holds only the key and that a subtype of a
    /// table-per-hierarchy entity declares (ADR-0034, §4.2).
    /// </summary>
    /// <param name="target">The CLR type of the target entity.</param>
    /// <param name="columns">The entity's columns that hold the target's key, in the key's leaf order.</param>
    /// <param name="declaringType">The type that declares the member: the only rows that write the columns.</param>
    /// <returns>The edge.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="target"/>, <paramref name="columns"/> or <paramref name="declaringType"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">A column is empty.</exception>
    public static ManyToOneEdge KeyOnly(Type target, KeyColumns columns, Type declaringType)
    {
        ArgumentNullException.ThrowIfNull(target);
        RequireComplete(columns);
        ArgumentNullException.ThrowIfNull(declaringType);

        return new ManyToOneEdge(target, columns, null, declaringType);
    }

    private static void RequireComplete(KeyColumns columns)
    {
        ArgumentNullException.ThrowIfNull(columns);

        if (!columns.IsComplete())
        {
            throw new ArgumentException("Every key column needs a name.", nameof(columns));
        }
    }
}
