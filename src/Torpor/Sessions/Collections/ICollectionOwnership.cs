namespace Torpor.Sessions.Collections;

/// <summary>The ownership scan requested only by the write visitor before an owner's collections.</summary>
internal interface ICollectionOwnership
{
    void VerifyOwnershipThrough(int count);
}
