namespace Torpor.Sql.Schema;

/// <summary>Why a table has a column, which decides its place in a creation script.</summary>
internal enum ColumnOrigin
{
    /// <summary>The entity of the table maps it.</summary>
    Mapped,

    /// <summary>A key-owning collection of another entity adds it.</summary>
    OwnerKey,

    /// <summary>It belongs to a table a collection has of its own: an element or a join table.</summary>
    Collection,
}

/// <summary>One declaration of a column: several entities may declare one column of a shared table.</summary>
/// <param name="Entity">The entity, or the collection, that declares it.</param>
/// <param name="Column">The column as it declares it.</param>
/// <param name="Origin">Why it declares it.</param>
internal sealed record DeclaredColumn(string Entity, ExpectedColumn Column, ColumnOrigin Origin);
