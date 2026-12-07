using System;
using System.Collections.Generic;

namespace Torpor.NHibernateReference.Baskets;

/// <summary>A parent with a collection of <see cref="Item"/>, the one-to-many under observation.</summary>
public sealed class Basket
{
    private readonly Guid _id;
    private IList<Item> _items = new List<Item>();

    private Basket(Guid id) => _id = id;

    // NHibernate creates hydrated instances through the parameterless constructor.
    private Basket()
        : this(Guid.Empty) { }

    /// <summary>Gets the identifier.</summary>
    public Guid Id => _id;

    /// <summary>Gets the items: NHibernate swaps the field for its own collection when it saves or loads the basket.</summary>
    public IList<Item> Items => _items;

    /// <summary>Creates a basket that is not saved yet.</summary>
    /// <param name="id">The identifier.</param>
    /// <returns>The new basket.</returns>
    public static Basket Create(Guid id) => new(id);

    /// <summary>Adds an item to the collection, without touching the item's own reference.</summary>
    /// <param name="item">The item.</param>
    public void Add(Item item) => _items.Add(item);

    /// <summary>Removes an item from the collection.</summary>
    /// <param name="item">The item.</param>
    public void Remove(Item item) => _items.Remove(item);

    /// <summary>Replaces the whole collection field with another instance.</summary>
    /// <param name="items">The new collection.</param>
    public void ReplaceItems(IList<Item> items) => _items = items;
}
