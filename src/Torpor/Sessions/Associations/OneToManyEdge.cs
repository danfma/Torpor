using System;
using Torpor.Mapping;
using Torpor.Sql;

namespace Torpor.Sessions.Associations;

/// <summary>
/// A one-to-many collection of an entity (ADR-0009, ADR-0019): the child type, the child's foreign key
/// column, which the collection loads by, and what it cascades. An inverse edge is written by the
/// child's own <c>ManyToOne</c> to this entity, so the factory checks that the child has one; a
/// key-owning edge (<see cref="OwnsKey"/>) names a column that is no member of
/// the child, which the child's <c>INSERT</c> carries and nothing updates.
/// </summary>
/// <param name="Child">The CLR type of the member entity.</param>
/// <param name="ForeignKey">The child's columns that hold the owner's key, in the key's leaf order (ADR-0026): mapped columns of the child for an inverse edge; for a key-owning edge the ones that are not, plus any the child maps itself, which it writes (shared).</param>
/// <param name="Cascade">What the collection cascades at the flush.</param>
/// <param name="Collection">The name of the collection field, for messages.</param>
/// <param name="BatchSize">How many owners' lazy collections one load joins (ADR-0017); <see cref="BatchSize.One"/> for none.</param>
/// <param name="Field">Reads the collection field of an owner.</param>
/// <param name="OwnerReference">Writes the owner into the reference of a child the collection loaded (ADR-0022); <see langword="null"/> when the child's reference is a key-only member.</param>
/// <param name="OptimisticLock">Whether a change of the collection's membership increments and checks the owner's version (<c>.OptimisticLock(false)</c> says no, ADR-0024).</param>
/// <param name="OwnsKey">Whether the collection owns the key column (<c>.Key(...)</c>, ADR-0019) instead of the child's own <c>ManyToOne</c> (<c>.Inverse(...)</c>, the default).</param>
public readonly record struct OneToManyEdge(
    Type Child,
    KeyColumns ForeignKey,
    Cascade Cascade,
    string Collection,
    BatchSize BatchSize,
    CollectionFieldReader Field,
    bool OwnsKey = false,
    bool OptimisticLock = true,
    OwnerReference? OwnerReference = null
)
{
    /// <summary>Creates the edge of a collection whose owner's key is one column; the parameters are named as the record's own.</summary>
    /// <param name="Child">The CLR type of the member entity.</param>
    /// <param name="ForeignKeyColumn">The child's column that holds the owner's key.</param>
    /// <param name="Cascade">What the collection cascades at the flush.</param>
    /// <param name="Collection">The name of the collection field, for messages.</param>
    /// <param name="BatchSize">How many owners' lazy collections one load joins.</param>
    /// <param name="Field">Reads the collection field of an owner.</param>
    /// <param name="OwnsKey">Whether the collection owns the key column.</param>
    /// <param name="OptimisticLock">Whether a change of the membership increments and checks the owner's version.</param>
    /// <param name="OwnerReference">Writes the owner into the reference of a child the collection loaded.</param>
    public OneToManyEdge(
        Type Child,
        string ForeignKeyColumn,
        Cascade Cascade,
        string Collection,
        BatchSize BatchSize,
        CollectionFieldReader Field,
        bool OwnsKey = false,
        bool OptimisticLock = true,
        OwnerReference? OwnerReference = null
    )
        : this(
            Child,
            KeyColumns.Of(ForeignKeyColumn),
            Cascade,
            Collection,
            BatchSize,
            Field,
            OwnsKey,
            OptimisticLock,
            OwnerReference
        ) { }
}
