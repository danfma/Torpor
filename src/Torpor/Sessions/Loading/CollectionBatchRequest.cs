using System.Collections.Generic;

namespace Torpor.Sessions.Loading;

/// <summary>
/// What a session needs to load the collections of several owners in one statement (ADR-0017,
/// Decision 3): the touched owner first, then the candidates, each one slot of the key array.
/// </summary>
/// <param name="Select">The select by an array of owner keys.</param>
/// <param name="ForeignKeyColumn">The child's column that holds the owner's key, read back from every row.</param>
/// <param name="OwnerKey">The owner's key, as its persistence binds it.</param>
/// <param name="Touched">The owner whose collection was read.</param>
/// <param name="Candidates">The other owners, verified by the scan.</param>
internal readonly record struct CollectionBatchRequest(
    string Select,
    string ForeignKeyColumn,
    ICollectionOwnerKey OwnerKey,
    object Touched,
    List<object> Candidates
);
