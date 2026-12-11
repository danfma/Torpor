using System;
using Torpor.Mapping;
using Torpor.Sessions;
using Torpor.Tests.Diagnostics;

namespace Torpor.Tests.Sessions.SchemaFixtures;

internal sealed class ApplianceMapping : ClassMapping<Appliance>
{
    public ApplianceMapping()
    {
        Schema("inventory");
        Table("appliances");
        Id<int>("<Id>k__BackingField");
        Property(appliance => appliance.Name);
        Property(appliance => appliance.Note);
        Property(appliance => appliance.Price);
        Property(appliance => appliance.Count);
        Property(appliance => appliance.Status).AsString();
        Property(appliance => appliance.Level).AsInteger();
        Property(appliance => appliance.Traits).AsInteger();
        Property(appliance => appliance.Mood).AsNativeEnum("appliance_mood");
        Version<int>("_version");
        ManyToOne<Crate?, Guid>("_crate").KeyOnly().Column("crate_id");
    }
}

internal sealed class CrateMapping : ClassMapping<Crate>
{
    public CrateMapping()
    {
        Table("crates");
        Id<Guid>("<Id>k__BackingField");
        OneToMany<Slot>("_slots").Key("crate_id").Cascade(Cascade.All | Cascade.DeleteOrphans);
    }
}

internal sealed class SlotMapping : ClassMapping<Slot>
{
    public SlotMapping()
    {
        Table("slots");
        Id<Guid>("<Id>k__BackingField");
        Property(slot => slot.Label);
    }
}

internal sealed class BadgeMapping : ClassMapping<Badge>
{
    public BadgeMapping()
    {
        Table("badges");
        Id<long>("<Id>k__BackingField");
        TenantId(badge => badge.Tenant);
        Property(badge => badge.IssuedAt);
    }
}
