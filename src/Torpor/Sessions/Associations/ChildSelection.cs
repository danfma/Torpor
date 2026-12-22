using Torpor.Sql;

namespace Torpor.Sessions.Associations;

/// <summary>What the select of one collection edge reads: the child's shape and the column that holds the owner's key.</summary>
/// <param name="Shape">The shape of the child entity.</param>
/// <param name="ForeignKey">The child's columns that hold the owner's key, in key order.</param>
/// <param name="Filter">The discriminator values of a collection of one table-per-hierarchy subtype; otherwise <see langword="null"/>.</param>
internal readonly record struct ChildSelection(
    EntityShape Shape,
    KeyColumns ForeignKey,
    DiscriminatorFilter? Filter = null
);
