using System;
using System.Collections.Generic;
using Torpor.Testing.Kernel;

namespace Torpor.Testing.Publishing.Tenancy;

public sealed class TenantBasket : IIdentified<int>
{
    private IList<TenantItem> _items = new List<TenantItem>();
    private Reference<GlobalLookup, int> _lookup;

    private TenantBasket() { }

    public int Id { get; private set; }
    public Guid Tenant { get; set; }
    public IEnumerable<TenantItem> Items => _items;
    public Reference<GlobalLookup, int> Lookup => _lookup;

    public void Add(TenantItem item)
    {
        _items.Add(item);
        item.PlaceIn(this);
    }

    public void ReplaceItems(IList<TenantItem> items) => _items = items;

    public void Remove(TenantItem item) => _items.Remove(item);

    public static TenantBasket Create(int id, Guid tenant = default) =>
        new() { Id = id, Tenant = tenant };
}

public sealed class TenantItem
{
    private Reference<TenantBasket, int> _basket;

    private TenantItem() { }

    public int Id { get; private set; }
    public Guid Tenant { get; set; }
    public Reference<TenantBasket, int> Basket => _basket;

    public void PlaceIn(TenantBasket basket) => _basket = basket;

    public void PointAt(int id) => _basket = id;

    public static TenantItem Create(int id, Guid tenant = default) =>
        new() { Id = id, Tenant = tenant };
}

public sealed class GlobalLookup : IIdentified<int>
{
    private GlobalLookup() { }

    public int Id { get; private set; }
    public string Name { get; private set; } = "";
}
