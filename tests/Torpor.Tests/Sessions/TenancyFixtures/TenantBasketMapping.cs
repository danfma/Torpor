using Torpor.Mapping;
using Torpor.Testing.Publishing.Tenancy;

namespace Torpor.Tests.Sessions.TenancyFixtures;

internal sealed class TenantBasketMapping : ClassMapping<TenantBasket>
{
    public TenantBasketMapping()
    {
        Table("tenant_baskets");
        Id<int>("<Id>k__BackingField");
        TenantId(basket => basket.Tenant);
        ManyToOne<GlobalLookup?, int>("_lookup");
        OneToMany<TenantItem>("_items")
            .Inverse("_basket")
            .BatchSize(3)
            .Cascade(Cascade.All | Cascade.DeleteOrphans);
    }
}

internal sealed class TenantItemMapping : ClassMapping<TenantItem>
{
    public TenantItemMapping()
    {
        Table("tenant_items");
        Id<int>("<Id>k__BackingField");
        TenantId(item => item.Tenant);
        ManyToOne<TenantBasket, int>("_basket");
    }
}

internal sealed class GlobalLookupMapping : ClassMapping<GlobalLookup>
{
    public GlobalLookupMapping()
    {
        Table("global_lookups");
        Id<int>("<Id>k__BackingField");
        Property(lookup => lookup.Name);
    }
}
