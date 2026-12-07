using System;

namespace Torpor.NHibernateReference.Baskets;

/// <summary>An item of a <see cref="Basket"/>; its own reference to the basket is the many-to-one side.</summary>
public sealed class Item
{
    private readonly Guid _id;
    private Basket? _basket;

    private Item(Guid id) => _id = id;

    // NHibernate creates hydrated instances through the parameterless constructor.
    private Item()
        : this(Guid.Empty) { }

    /// <summary>Gets the identifier.</summary>
    public Guid Id => _id;

    /// <summary>Gets the basket this item points to; null until it is set.</summary>
    public Basket? Basket => _basket;

    /// <summary>Creates an item that is not saved yet.</summary>
    /// <param name="id">The identifier.</param>
    /// <returns>The new item.</returns>
    public static Item Create(Guid id) => new(id);

    /// <summary>Points the item at a basket: the many-to-one side of the relationship.</summary>
    /// <param name="basket">The basket.</param>
    public void PlaceIn(Basket basket) => _basket = basket;
}
