using System;
using Ordering.Domain.Orders;

namespace Torpor.Npgsql.Scenarios.Parcels;

/// <summary>A parcel that may belong to an order: a nullable strong identifier, read through a lifted converter.</summary>
public sealed class Parcel
{
    private readonly Guid _id;
    private readonly OrderId? _orderId;

    public Parcel(Guid id, OrderId? orderId)
    {
        _id = id;
        _orderId = orderId;
    }

    private Parcel() { }

    public Guid Id => _id;

    public OrderId? OrderId => _orderId;
}
