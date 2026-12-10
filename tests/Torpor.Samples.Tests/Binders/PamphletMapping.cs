using System;
using Torpor.Mapping;

namespace Torpor.Samples.Tests.Binders;

public sealed class PamphletMapping : ClassMapping<Pamphlet>
{
    public PamphletMapping()
    {
        Table("pamphlets");
        Id<Guid>("_id");
        Field<string>("_text");
    }
}
