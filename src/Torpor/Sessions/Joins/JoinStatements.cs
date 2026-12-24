namespace Torpor.Sessions.Joins;

/// <summary>The writes of one many-to-many edge's join table.</summary>
/// <param name="Insert">Inserts one link.</param>
/// <param name="Delete">Deletes one link.</param>
/// <param name="DeleteByOwner">Deletes every link of an owner.</param>
/// <param name="SharedOwnerLeaves">
/// For each leaf of the target's key, the leaf of the owner's key that writes the same column, or
/// <c>-1</c>; <see langword="null"/> when the keys share none.
/// </param>
internal sealed record JoinStatements(
    string Insert,
    string Delete,
    string DeleteByOwner,
    int[]? SharedOwnerLeaves
);
