using System;
using Torpor.Mapping;

namespace Torpor.Samples.Tests.Binders;

public sealed class MarkMapping : ClassMapping<Mark>
{
    public MarkMapping()
    {
        Table("marks");
        Id<Guid>("_id");
        Field<string>("_text");
    }
}
