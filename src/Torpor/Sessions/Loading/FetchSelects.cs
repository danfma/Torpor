using Torpor.Sessions.Collections;

namespace Torpor.Sessions.Loading;

/// <summary>The statements of a collection edge a fetch uses, and the owner's key that binds them.</summary>
/// <param name="Single">The select by one owner's key.</param>
/// <param name="Array">The select by an array of owner keys.</param>
/// <param name="ForeignKeyColumn">The child's column that holds the owner's key.</param>
/// <param name="OwnerKey">The owner's key, as its persistence binds it.</param>
internal readonly record struct FetchSelects(
    string Single,
    string Array,
    string ForeignKeyColumn,
    ICollectionOwnerKey OwnerKey
);
