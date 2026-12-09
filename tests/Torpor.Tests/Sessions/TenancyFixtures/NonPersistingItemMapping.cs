using Torpor.Mapping;
using Torpor.Testing.Publishing.Tenancy;

namespace Torpor.Tests.Sessions.TenancyFixtures;

internal sealed class NonPersistingItemMapping : ClassMapping<NonPersistingItem>
{
    public NonPersistingItemMapping()
    {
        Table("tenant_items");
        Id<int>("_id");
        TenantId(item => item.Tenant);
        ManyToOne<NonPersistingBasket, int>("_basket");
    }
}
