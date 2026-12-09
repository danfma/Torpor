using System;
using Torpor.Mapping;

namespace Torpor.Samples.Tests.Binders;

public sealed class SheetMapping : ClassMapping<Sheet>
{
    public SheetMapping()
    {
        Table("sheets");
        Id<Guid>("_id");
        Field<string>("_text");
        Version<int>("_version");

        OneToMany<Mark>("_marks").Key("sheet_id").Cascade(Cascade.All | Cascade.DeleteOrphans);
    }
}
