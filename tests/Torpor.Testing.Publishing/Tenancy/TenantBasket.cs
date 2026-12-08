using System;
using System.Collections.Generic;
using Torpor.Testing.Publishing.LazyLoading;

namespace Torpor.Testing.Publishing.Tenancy;

public sealed class TenantBasket
{
    private IList<TenantItem> _items = new List<TenantItem>();
    private LazyRef<GlobalLookup, int> _lookup;

    private TenantBasket() { }

    public int Id { get; private set; }
    public Guid Tenant { get; set; }
    public IEnumerable<TenantItem> Items => _items;
    public GlobalLookup? Lookup => _lookup.Value;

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
    private LazyRef<TenantBasket, int> _basket;

    private TenantItem() { }

    public int Id { get; private set; }
    public Guid Tenant { get; set; }
    public TenantBasket Basket => _basket.Value!;

    public void PlaceIn(TenantBasket basket) => _basket.Set(basket, basket.Id);

    public void PointAt(int id) => _basket.SetId(id);

    public static TenantItem Create(int id, Guid tenant = default) =>
        new() { Id = id, Tenant = tenant };
}

public sealed class GlobalLookup
{
    private GlobalLookup() { }

    public int Id { get; private set; }
    public string Name { get; private set; } = "";
}
