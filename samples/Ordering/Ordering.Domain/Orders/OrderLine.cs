using System;
using Ordering.Domain.LazyLoading;

namespace Ordering.Domain.Orders;

/// <summary>A line of an <see cref="Order"/>; it owns the foreign key, through its reference to the order.</summary>
public sealed class OrderLine
{
    private readonly Guid _id;
    private string _description;
    private int _quantity;

    // Plain, never readonly: Value caches the order in the struct (TORP0032).
    private LazyRef<Order, OrderId> _order;

    public OrderLine(Guid id, string description, int quantity)
    {
        _id = id;
        _description = description;
        _quantity = quantity;
    }

    // Used only by hydration, which writes every mapped field afterwards.
    private OrderLine() => _description = "";

    public Guid Id => _id;

    public string Description => _description;

    public int Quantity => _quantity;

    /// <summary>Gets the order's id without loading the order; null while the line belongs to none.</summary>
    public OrderId? OrderId => _order.HasValue ? _order.Id : null;

    public void PlaceIn(Order order) => _order.Set(order, order.Id);
}
