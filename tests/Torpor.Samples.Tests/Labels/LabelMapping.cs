using System;
using Torpor.Mapping;

namespace Torpor.Samples.Tests.Labels;

public sealed class LabelMapping : ClassMapping<Label>
{
    public LabelMapping()
    {
        Table("labels");
        Id<Guid>("_id");
    }
}
