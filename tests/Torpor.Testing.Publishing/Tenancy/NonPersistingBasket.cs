using System;
using System.Collections.Generic;
using Torpor.Testing.Kernel;

namespace Torpor.Testing.Publishing.Tenancy;

public sealed class NonPersistingBasket : IIdentified<int>
{
    private int _id;
    private IList<NonPersistingItem> _items = new List<NonPersistingItem>();

    private NonPersistingBasket() { }

    public int Id => _id;

    public Guid Tenant { get; private set; }

    public IList<NonPersistingItem> Items => _items;

    public void ReplaceItems(IList<NonPersistingItem> items) => _items = items;

    public void Add(NonPersistingItem item)
    {
        item.PlaceIn(this);
        _items.Add(item);
    }
}
