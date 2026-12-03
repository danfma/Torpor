using System;
using Ordering.Domain.Pricing;
using Ordering.Domain.Versioning;

namespace Ordering.Domain.Orders;

public sealed class Order : VersionedEntity
{
    private readonly OrderId _id;
    private OrderStatus _status;
    private Money _total;
    private string? _notes;
    private DateTimeOffset? _placedAt;

    public Order(OrderId id, OrderNumber number, Money total)
    {
        _id = id;
        _total = total;
        Number = number;
    }

    // Used only by hydration, which writes every mapped field afterwards.
    private Order() { }

    public OrderId Id => _id;

    public OrderNumber Number { get; init; }

    public OrderStatus Status => _status;

    public Money Total => _total;

    public string? Notes => _notes;

    public DateTimeOffset? PlacedAt => _placedAt;

    public void Annotate(string notes) => _notes = notes;

    public void Reprice(Money total)
    {
        if (_status != OrderStatus.Draft)
        {
            throw new InvalidOperationException("Only draft orders can be repriced.");
        }

        _total = total;
    }

    public void Place(DateTimeOffset now)
    {
        if (_status != OrderStatus.Draft)
        {
            throw new InvalidOperationException("Only draft orders can be placed.");
        }

        _status = OrderStatus.Placed;
        _placedAt = now;
    }
}
