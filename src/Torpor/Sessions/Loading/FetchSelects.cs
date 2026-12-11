using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sql;

namespace Torpor.Sessions.Loading;

/// <summary>The statements of a collection edge a fetch uses, and the owner's key that binds them.</summary>
/// <param name="Single">The select by one owner's key.</param>
/// <param name="Array">The select by an array of owner keys.</param>
/// <param name="ForeignKey">The child's columns that hold the owner's key, in key order.</param>
/// <param name="OwnerKey">The owner's key, as its persistence binds it.</param>
internal readonly record struct FetchSelects(
    string Single,
    string Array,
    KeyColumns ForeignKey,
    ICollectionOwnerKey OwnerKey
);
