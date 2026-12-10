using System;
using Torpor.Mapping;

namespace Torpor.Samples.Tests.Binders;

public sealed class DrawerMapping : ClassMapping<Drawer>
{
    public DrawerMapping()
    {
        Table("drawers");
        Id<Guid>("_id");
        TenantId(drawer => drawer.Tenant);
    }
}
