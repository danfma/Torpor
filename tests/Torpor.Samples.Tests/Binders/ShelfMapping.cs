using System;
using Torpor.Mapping;

namespace Torpor.Samples.Tests.Binders;

public sealed class ShelfMapping : ClassMapping<Shelf>
{
    public ShelfMapping()
    {
        Table("shelves");
        Id<Guid>("_id");

        OneToMany<Pamphlet>("_items")
            .Key("shelf_id")
            .Cascade(Cascade.All | Cascade.DeleteOrphans)
            .OptimisticLock(false);
    }
}
