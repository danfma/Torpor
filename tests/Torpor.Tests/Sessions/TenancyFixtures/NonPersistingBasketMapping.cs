using Torpor.Mapping;
using Torpor.Testing.Publishing.Tenancy;

namespace Torpor.Tests.Sessions.TenancyFixtures;

internal sealed class NonPersistingBasketMapping : ClassMapping<NonPersistingBasket>
{
    public NonPersistingBasketMapping()
    {
        Table("tenant_baskets");
        Id<int>("_id");
        TenantId(basket => basket.Tenant);
        OneToMany<NonPersistingItem>("_items").Inverse("_basket");
    }
}
