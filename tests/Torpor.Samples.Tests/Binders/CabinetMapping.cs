using System;
using Torpor.Mapping;

namespace Torpor.Samples.Tests.Binders;

public sealed class CabinetMapping : ClassMapping<Cabinet>
{
    public CabinetMapping()
    {
        Table("cabinets");
        Id<Guid>("_id");
        TenantId(cabinet => cabinet.Tenant);
        Version<int>("_version");

        OneToMany<Drawer>("_drawers")
            .Key("cabinet_id")
            .Cascade(Cascade.All | Cascade.DeleteOrphans);
    }
}
