using System;
using Torpor.Mapping;

namespace Torpor.Allocations.Tests;

internal sealed class TagMapping : ClassMapping<Tag>
{
    public TagMapping()
    {
        Table("tags");
        Id<Guid>("_id");
        Field<string>("_label");
    }
}
