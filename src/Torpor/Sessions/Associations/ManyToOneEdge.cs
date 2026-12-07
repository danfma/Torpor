using System;

namespace Torpor.Sessions.Associations;

/// <summary>
/// A many-to-one association of an entity (ADR-0008): the entity its reference points to. The session
/// ranks entity types by these edges, so a parent is written before the children that reference it.
/// </summary>
/// <param name="Target">The CLR type of the target entity.</param>
/// <param name="Column">The entity's column that holds the target's key, which a collection of the target loads by.</param>
public readonly record struct ManyToOneEdge(Type Target, string Column);
