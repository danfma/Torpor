using System;

namespace Torpor.Sessions.Associations;

/// <summary>
/// A many-to-one association of an entity (ADR-0008): the entity its reference points to. The session
/// ranks entity types by these edges, so a parent is written before the children that reference it.
/// </summary>
/// <param name="Target">The CLR type of the target entity.</param>
/// <param name="Columns">The entity's columns that hold the target's key, in the key's leaf order (ADR-0026); one for an ordinary key. A collection of the target loads by them.</param>
public readonly record struct ManyToOneEdge(Type Target, KeyColumns Columns)
{
    /// <summary>Creates the edge of a reference whose key is one column.</summary>
    /// <param name="target">The CLR type of the target entity.</param>
    /// <param name="column">The entity's column that holds the target's key.</param>
    public ManyToOneEdge(Type target, string column)
        : this(target, KeyColumns.Of(column)) { }
}
