using System;
using Torpor.Mapping;

namespace Torpor.Samples.Tests.Binders;

public sealed class ArchiveMapping : ClassMapping<Archive>
{
    public ArchiveMapping()
    {
        Schema("vault");
        Table("archives");
        Id<Guid>("_id");
        Version<uint>("_rowVersion").Column("xmin").Generated(VersionGeneration.Always);

        OneToMany<Folio>("_folios").Key("archive_id").Cascade(Cascade.All | Cascade.DeleteOrphans);
    }
}
