namespace Torpor.Sessions.Tracking;

/// <summary>Where a <see cref="StagedIdentifierIndex{TId}"/> reads back the identifier of an entry it indexes.</summary>
/// <typeparam name="TId">The identifier type.</typeparam>
internal interface IStagedIdentifiers<out TId>
{
    /// <summary>Gets the identifier of the entry at a position, in the order the entries were added.</summary>
    /// <param name="index">The position of an entry already added.</param>
    /// <returns>The identifier.</returns>
    TId IdentifierAt(int index);
}
