using System;

namespace Torpor.Sql;

/// <summary>
/// A many-to-one reference of an entity, as its shape describes it (ADR-0008, Decision 3): the
/// entity it points to, the ordinal of its foreign key column and whether that column is nullable.
/// The session ranks entity types by these edges, so parents are written before their children.
/// </summary>
/// <param name="Target">The CLR type of the target entity.</param>
/// <param name="Ordinal">The hydrate ordinal of the foreign key column.</param>
/// <param name="IsNullable">Whether the foreign key may be NULL, that is, the reference may be empty.</param>
public readonly record struct EntityReference(Type Target, int Ordinal, bool IsNullable);
