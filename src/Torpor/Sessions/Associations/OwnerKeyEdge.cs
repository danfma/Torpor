using Torpor.Sql;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Associations;

/// <summary>
/// The key-owning collection (ADR-0019) a child type belongs to: where its owner's key is stored, and
/// the names its messages use. A composite owner key may share columns with the child (ADR-0026,
/// Decision 4): the child writes those, and its <c>INSERT</c> appends only the others.
/// </summary>
/// <param name="Columns">The columns of the child's table that hold the owner's key, in the key's leaf order.</param>
/// <param name="Owner">The name of the owner entity.</param>
/// <param name="Collection">The name of the collection field.</param>
/// <param name="Shape">The child's shape with the owner key columns it does not map, which its statements and its owner's array select use.</param>
/// <param name="SharedOrdinals">
/// For each leaf of the owner's key, in key order, the child's shape ordinal of the column the child
/// writes it in, or -1 when the collection writes it; <see langword="null"/> when the collection writes
/// every leaf.
/// </param>
/// <param name="Child">
/// The member type of the collection. In a table-per-hierarchy it may be one subtype, whose
/// siblings share the table and are no member of any owner (ADR-0034, §4.2).
/// </param>
internal sealed record OwnerKeyEdge(
    KeyColumns Columns,
    string Owner,
    string Collection,
    EntityShape Shape,
    int[]? SharedOrdinals = null,
    System.Type? Child = null
)
{
    /// <summary>
    /// For each leaf of the owner's key, the parameter of the child's <c>INSERT</c> that writes its
    /// shared column, or -1 for a leaf the collection writes; <see langword="null"/> as
    /// <see cref="SharedOrdinals"/>. Computed once per edge.
    /// </summary>
    public int[]? SharedInsertParameters { get; } =
        SharedOrdinals is null
            ? null
            : System.Array.ConvertAll(SharedOrdinals, ordinal =>
                ordinal < 0 ? -1 : EntityStatementSyntax.InsertParameterOf(Shape, ordinal)
            );

    /// <summary>Whether the collection holds every row of the child, of whatever type.</summary>
    public bool OwnsEveryRow => Child is null;

    /// <summary>Whether <paramref name="entity"/> belongs to an owner of this collection.</summary>
    public bool Owns(object entity) => Child is null || Child.IsInstanceOfType(entity);
}
