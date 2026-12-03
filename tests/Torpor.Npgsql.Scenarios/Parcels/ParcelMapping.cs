using System;
using Ordering.Domain.Orders;
using Torpor.Mapping;

namespace Torpor.Npgsql.Scenarios.Parcels;

/// <summary>Maps the nullable order identifier through the lifted <c>ConvertedBy</c> and a counting converter.</summary>
public sealed class ParcelMapping : ClassMapping<Parcel>
{
    public ParcelMapping()
    {
        Table("parcels");
        Id<Guid>("_id");
        Field<OrderId?>("_orderId").ConvertedBy<CountingOrderIdConverter, OrderId, Guid>();
    }
}
