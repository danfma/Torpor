using System;
using Torpor.Mapping;

namespace Torpor.Allocations.Tests;

internal sealed class StampMapping : ClassMapping<Stamp>
{
    public StampMapping()
    {
        Table("stamps");
        Id<Guid>("_id");
        Field<string>("_label");
        Version<uint>("_rowVersion").Column("xmin").Generated(VersionGeneration.Always);
    }
}
