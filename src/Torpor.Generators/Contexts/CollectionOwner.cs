using System.Linq;
using Torpor.Generators.Mapping;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts;

/// <summary>
/// The collections a mapped class declares, with the name a diagnostic gives it. What they own of
/// their children holds for a context even when no code is generated for the class itself.
/// </summary>
internal sealed record CollectionOwner(string Name, EquatableArray<ChildCollection> Collections)
{
    public static CollectionOwner Of(string name, EquatableArray<CollectionMap> collections) =>
        new(name, EquatableArray.From(collections.Select(ChildCollection.Of)));
}
