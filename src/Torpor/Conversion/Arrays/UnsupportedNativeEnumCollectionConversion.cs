using Torpor.Sql;

namespace Torpor.Conversion.Arrays;

/// <summary>
/// The entry of an array or a list of a native database enum: binding one needs the parameter typed
/// as the database's enum array, which Torpor cannot name yet, so every use is refused.
/// </summary>
internal sealed class UnsupportedNativeEnumCollectionConversion<TCollection, TElement>(
    string registration,
    string databaseType
) : RejectedConversion<TCollection>
{
    public override string Registration => registration;

    protected override string Reason =>
        $"An array or list of '{TypeNames.Of<TElement>()}' is not supported yet: it is stored as the "
        + $"native database enum {databaseType}. Write one hole per value.";
}
