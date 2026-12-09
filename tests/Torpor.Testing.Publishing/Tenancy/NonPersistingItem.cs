using System;
using Torpor.Testing.Publishing.LazyLoading;

namespace Torpor.Testing.Publishing.Tenancy;

public sealed class NonPersistingItem
{
    private int _id;
    private LazyRef<NonPersistingBasket, int> _basket;

    public NonPersistingItem(int id, Guid tenant)
    {
        _id = id;
        Tenant = tenant;
    }

    private NonPersistingItem() { }

    public Guid Tenant { get; private set; }

    public void PlaceIn(NonPersistingBasket basket) => _basket.Set(basket, basket.Id);
}
