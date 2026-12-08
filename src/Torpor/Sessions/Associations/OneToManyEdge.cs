using System;
using Torpor.Mapping;

namespace Torpor.Sessions.Associations;

/// <summary>
/// An inverse one-to-many collection of an entity (ADR-0009): the child type, the child's foreign key
/// column, which the collection loads by, and what it cascades. The child's own <c>ManyToOne</c> to
/// this entity writes the key, so the factory checks that the child has one.
/// </summary>
/// <param name="Child">The CLR type of the member entity.</param>
/// <param name="ForeignKeyColumn">The child's column that holds the owner's key.</param>
/// <param name="Cascade">What the collection cascades at the flush.</param>
/// <param name="Collection">The name of the collection field, for messages.</param>
/// <param name="BatchSize">How many owners' lazy collections one load joins (ADR-0017); <see cref="Loading.BatchSize.One"/> for none.</param>
/// <param name="Field">Reads the collection field of an owner.</param>
public readonly record struct OneToManyEdge(
    Type Child,
    string ForeignKeyColumn,
    Cascade Cascade,
    string Collection,
    Loading.BatchSize BatchSize,
    CollectionFieldReader Field
);
