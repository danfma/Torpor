namespace Torpor.Sessions.Collections;

/// <summary>The ownership scan requested only by the write visitor before an owner's collections.</summary>
internal interface ICollectionOwnership
{
    /// <summary>Verifies ownership up to the given entry count using the flush's verification cursor.</summary>
    void VerifyOwnershipThrough(int count);
}
