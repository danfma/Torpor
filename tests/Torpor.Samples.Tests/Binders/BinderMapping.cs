using System;
using Torpor.Mapping;

namespace Torpor.Samples.Tests.Binders;

public sealed class BinderMapping : ClassMapping<Binder>
{
    public BinderMapping()
    {
        Table("binders");
        Id<Guid>("_id");
        Field<string>("_name");
        Field<string>("_stamp");
        Version<int>("_version");

        OneToMany<Sheet>("_sheets").Key("binder_id").Cascade(Cascade.All | Cascade.DeleteOrphans);

        OneToMany<Tag>("_tags").Key("binder_id").Cascade(Cascade.All | Cascade.DeleteOrphans);

        OneToMany<Note>("_notes")
            .Key("binder_id")
            .Cascade(Cascade.All | Cascade.DeleteOrphans)
            .OptimisticLock(false);
    }
}
