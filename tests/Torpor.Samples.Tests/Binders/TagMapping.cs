using System;
using Torpor.Mapping;

namespace Torpor.Samples.Tests.Binders;

public sealed class TagMapping : ClassMapping<Tag>
{
    public TagMapping()
    {
        Table("tags");
        Id<Guid>("_id");
        Field<string>("_text");
    }
}
