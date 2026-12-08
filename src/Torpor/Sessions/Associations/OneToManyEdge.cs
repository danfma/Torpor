using System;
using Torpor.Mapping;

namespace Torpor.Sessions.Associations;

/// <summary>
/// A one-to-many collection of an entity (ADR-0009, ADR-0019): the child type, the child's foreign key
/// column, which the collection loads by, and what it cascades. An inverse edge is written by the
/// child's own <c>ManyToOne</c> to this entity, so the factory checks that the child has one; a
/// key-owning edge (<see cref="Inverse"/> <see langword="false"/>) names a column that is no member of
/// the child, which the child's <c>INSERT</c> carries and nothing updates.
/// </summary>
/// <param name="Child">The CLR type of the member entity.</param>
/// <param name="ForeignKeyColumn">The child's column that holds the owner's key: a mapped column of the child for an inverse edge, one that is not for a key-owning edge.</param>
/// <param name="Cascade">What the collection cascades at the flush.</param>
/// <param name="Collection">The name of the collection field, for messages.</param>
/// <param name="BatchSize">How many owners' lazy collections one load joins (ADR-0017); <see cref="BatchSize.One"/> for none.</param>
/// <param name="Field">Reads the collection field of an owner.</param>
/// <param name="Inverse">Whether the child's own <c>ManyToOne</c> owns the key (<c>.Inverse(...)</c>, the default) or the collection does (<c>.Key(...)</c>).</param>
public readonly record struct OneToManyEdge(
    Type Child,
    string ForeignKeyColumn,
    Cascade Cascade,
    string Collection,
    BatchSize BatchSize,
    CollectionFieldReader Field,
    bool Inverse = true
);
