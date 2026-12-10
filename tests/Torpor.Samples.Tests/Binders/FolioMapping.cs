using System;
using Torpor.Mapping;

namespace Torpor.Samples.Tests.Binders;

public sealed class FolioMapping : ClassMapping<Folio>
{
    public FolioMapping()
    {
        Schema("vault");
        Table("folios");
        Id<Guid>("_id");
        Field<string>("_text");
    }
}
