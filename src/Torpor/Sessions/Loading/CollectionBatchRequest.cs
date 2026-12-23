using System.Collections.Generic;
using Torpor.Sessions.Collections;
using Torpor.Sql;

namespace Torpor.Sessions.Loading;

/// <summary>
/// What a session needs to load the collections of several owners in one statement (ADR-0017,
/// Decision 3): the touched owner first, then the candidates, each one slot of the key array.
/// </summary>
/// <remarks>
/// Query fetch reuses these slots without a lazy scan: Touched is the first fetched parent and
/// Candidates are the remaining fetched parents, in result order. ScalarSelect is supplied by
/// fetches, which may have only one owner; lazy batches always have candidates.
/// </remarks>
/// <param name="Select">The select by an array of owner keys.</param>
/// <param name="ForeignKey">The columns of the select that hold the owner's key, read back from every row.</param>
/// <param name="OwnerKey">The owner's key, as its persistence binds it.</param>
/// <param name="Touched">The owner whose collection was read.</param>
/// <param name="Candidates">The other owners, verified by the scan.</param>
/// <param name="ScalarSelect">The scalar select for a fetch with one owner.</param>
/// <param name="Scope">What binds the select's parameters after the key; <see langword="null"/> for the child's own.</param>
/// <param name="AllowDatabaseTypes">Whether the owner's composite key has any database-typed leaf (such as a native enum).</param>
internal readonly record struct CollectionBatchRequest(
    string Select,
    KeyColumns ForeignKey,
    ICollectionOwnerKey OwnerKey,
    object Touched,
    List<object> Candidates,
    string? ScalarSelect = null,
    bool AllowDatabaseTypes = false,
    ICollectionScopeBinder? Scope = null
)
{
    internal bool UsesArray => Candidates.Count > 0;

    internal string CommandText => UsesArray ? Select : ScalarSelect ?? Select;
}
